using CrmApp.Models;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public sealed class MemberOperationsStore(NpgsqlDataSource dataSource)
{
    public async Task<MemberOperationsViewModel?> GetAsync(Guid memberId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        string name;
        string memberNumber;
        string memberStatus;
        string? membershipCategory;
        DateTimeOffset? expiresAt;
        await using (var command = new NpgsqlCommand("""
            SELECT member.full_name, member.member_number, member.membership_status,
                   membership.category, membership.expires_at
            FROM clubcrm.members member
            LEFT JOIN LATERAL (
                SELECT category, expires_at FROM clubcrm.memberships
                WHERE member_id = member.id ORDER BY created_at DESC LIMIT 1
            ) membership ON true
            WHERE member.id = @member_id AND member.record_status = 'LIVE';
            """, connection))
        {
            command.Parameters.AddWithValue("member_id", memberId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) return null;
            name = reader.GetString(0);
            memberNumber = reader.GetString(1);
            memberStatus = reader.GetString(2);
            membershipCategory = reader.IsDBNull(3) ? null : reader.GetString(3);
            expiresAt = reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4);
        }

        var packages = new List<MembershipPackageOption>();
        await using (var command = new NpgsqlCommand("""
            SELECT id, name, category, fee, currency_code::text, duration_days
            FROM clubcrm.membership_packages WHERE is_active AND NOT is_test AND currency_code IS NOT NULL ORDER BY fee, name;
            """, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                packages.Add(new(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetDecimal(3), reader.GetString(4).Trim(), reader.GetInt32(5)));
        }

        var rewards = new List<RewardOption>();
        await using (var command = new NpgsqlCommand("""
            SELECT id, name, points_cost FROM clubcrm.rewards
            WHERE status='Active' AND NOT is_test ORDER BY points_cost, name;
            """, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                rewards.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetInt32(2)));
        }

        var payments = new List<MemberPaymentRecord>();
        await using (var command = new NpgsqlCommand("""
            SELECT id, transaction_reference, transaction_type, amount, currency_code::text, status, payment_method, created_at
            FROM clubcrm.payment_transactions WHERE member_id = @member_id
            ORDER BY created_at DESC LIMIT 20;
            """, connection))
        {
            command.Parameters.AddWithValue("member_id", memberId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                payments.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetDecimal(3), reader.IsDBNull(4) ? null : reader.GetString(4).Trim(), reader.GetString(5), reader.GetString(6), reader.GetFieldValue<DateTimeOffset>(7)));
        }

        var ticketLedger = new List<MemberLedgerRecord>();
        long ticketBalance = 0;
        long eTicketBalance = 0;
        await using (var command = new NpgsqlCommand("""
            SELECT reason, operation, quantity, is_electronic, created_at
            FROM clubcrm.member_ticket_ledger WHERE member_id = @member_id
            ORDER BY created_at DESC, id DESC LIMIT 20;
            """, connection))
        {
            command.Parameters.AddWithValue("member_id", memberId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                ticketLedger.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetBoolean(3), reader.GetFieldValue<DateTimeOffset>(4)));
            }
        }
        await using (var balanceCommand = new NpgsqlCommand("""
            SELECT COALESCE(sum(CASE operation WHEN 'Earned' THEN quantity ELSE -quantity END), 0),
                   COALESCE(sum(CASE WHEN is_electronic THEN CASE operation WHEN 'Earned' THEN quantity ELSE -quantity END ELSE 0 END), 0)
            FROM clubcrm.member_ticket_ledger WHERE member_id=@member_id;
            """, connection))
        {
            balanceCommand.Parameters.AddWithValue("member_id", memberId);
            await using var balanceReader = await balanceCommand.ExecuteReaderAsync(cancellationToken);
            if (await balanceReader.ReadAsync(cancellationToken))
            {
                ticketBalance = balanceReader.GetInt64(0);
                eTicketBalance = balanceReader.GetInt64(1);
            }
        }

        var points = new List<MemberPointsRecord>();
        int loyaltyBalance;
        await using (var command = new NpgsqlCommand("""
            SELECT COALESCE((SELECT balance FROM clubcrm.loyalty_accounts WHERE member_id=@member_id), 0),
                   transaction.points_change, transaction.reason, transaction.created_at
            FROM (SELECT points_change, reason, created_at FROM clubcrm.loyalty_transactions
                  WHERE member_id=@member_id ORDER BY created_at DESC LIMIT 20) transaction
            RIGHT JOIN (SELECT 1) anchor ON true;
            """, connection))
        {
            command.Parameters.AddWithValue("member_id", memberId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            loyaltyBalance = 0;
            while (await reader.ReadAsync(cancellationToken))
            {
                loyaltyBalance = reader.GetInt32(0);
                if (!reader.IsDBNull(1)) points.Add(new(reader.GetInt32(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3)));
            }
        }

        return new MemberOperationsViewModel
        {
            MemberId = memberId, MemberName = name, MemberNumber = memberNumber, MemberStatus = memberStatus,
            MembershipCategory = membershipCategory, MembershipExpiresAt = expiresAt, Packages = packages,
            Rewards = rewards, Payments = payments, TicketLedger = ticketLedger, PointsLedger = points,
            LoyaltyBalance = loyaltyBalance, TicketBalance = ticketBalance, ETicketBalance = eTicketBalance
        };
    }

    public async Task<Guid> RequestRenewalAsync(MembershipRenewalInput input, Guid approvedBy, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        int days;
        decimal fee;
        string packageName;
        string currencyCode;
        await using (var package = new NpgsqlCommand("""
            SELECT name, duration_days, fee, currency_code::text FROM clubcrm.membership_packages
            WHERE id=@package_id AND is_active AND NOT is_test AND currency_code IS NOT NULL;
            """, connection, transaction))
        {
            package.Parameters.AddWithValue("package_id", input.PackageId);
            await using var reader = await package.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("The selected membership package is unavailable.");
            packageName = reader.GetString(0);
            days = reader.GetInt32(1);
            fee = reader.GetDecimal(2);
            currencyCode = reader.GetString(3).Trim();
        }

        if (fee <= 0) throw new InvalidOperationException("A zero-fee package cannot be processed through the payment renewal workflow.");
        var key = input.IdempotencyKey.ToString("N");
        await using (var renew = new NpgsqlCommand("SELECT clubcrm.renew_membership(@member_id, @days, @amount, @key);", connection, transaction))
        {
            renew.Parameters.AddWithValue("member_id", input.MemberId);
            renew.Parameters.AddWithValue("days", days);
            renew.Parameters.AddWithValue("amount", fee);
            renew.Parameters.AddWithValue("key", key);
            var paymentId = (Guid)(await renew.ExecuteScalarAsync(cancellationToken) ?? throw new InvalidOperationException("PostgreSQL did not create a pending renewal."));
            await using var metadata = new NpgsqlCommand("""
                UPDATE clubcrm.payment_transactions
                SET payment_method=@method, currency_code=@currency_code,
                    metadata = metadata || jsonb_build_object('package_id', @package_id, 'package_name', @package_name, 'requested_by_user_id', @user_id::text)
                WHERE id=@payment_id AND member_id=@member_id AND transaction_type='Membership Renewal'
                  AND amount=@amount AND status='Pending'
                  AND (metadata->>'package_id' IS NULL OR metadata->>'package_id'=@package_id::text);
                """, connection, transaction);
            metadata.Parameters.AddWithValue("method", input.PaymentMethod);
            metadata.Parameters.AddWithValue("currency_code", currencyCode);
            metadata.Parameters.AddWithValue("package_id", input.PackageId);
            metadata.Parameters.AddWithValue("package_name", packageName);
            metadata.Parameters.AddWithValue("user_id", approvedBy);
            metadata.Parameters.AddWithValue("payment_id", paymentId);
            metadata.Parameters.AddWithValue("member_id", input.MemberId);
            metadata.Parameters.AddWithValue("amount", fee);
            if (await metadata.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("This idempotency key is already associated with a different renewal request.");
            await transaction.CommitAsync(cancellationToken);
            return paymentId;
        }
    }

    public async Task<bool> ConfirmRenewalAsync(Guid memberId, Guid paymentId, Guid approvedBy, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        int packageId;
        await using (var confirm = new NpgsqlCommand("""
            UPDATE clubcrm.payment_transactions
            SET status='Completed', metadata=metadata || jsonb_build_object('confirmed_by_user_id', @user_id::text, 'confirmed_at', now())
            WHERE id=@payment_id AND member_id=@member_id AND transaction_type='Membership Renewal' AND status='Pending'
            RETURNING (metadata->>'package_id')::integer;
            """, connection, transaction))
        {
            confirm.Parameters.AddWithValue("payment_id", paymentId);
            confirm.Parameters.AddWithValue("member_id", memberId);
            confirm.Parameters.AddWithValue("user_id", approvedBy);
            var result = await confirm.ExecuteScalarAsync(cancellationToken);
            if (result is null) return false;
            packageId = (int)result;
        }

        await using (var update = new NpgsqlCommand("""
            UPDATE clubcrm.memberships membership
            SET category=package.category, package_id=package.id, fee=package.fee,
                starts_at=renewal.starts_at, expires_at=renewal.expires_at, status='Active'
            FROM clubcrm.membership_renewals renewal
            JOIN clubcrm.membership_packages package ON package.id=@package_id
            WHERE renewal.payment_id=@payment_id AND renewal.member_id=@member_id AND renewal.status='Pending'
              AND membership.id=renewal.membership_id;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("payment_id", paymentId);
            update.Parameters.AddWithValue("member_id", memberId);
            update.Parameters.AddWithValue("package_id", packageId);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("The pending renewal could not be applied to the member's current membership.");
        }

        await using (var completeRenewal = new NpgsqlCommand("""
            UPDATE clubcrm.membership_renewals SET status='Completed'
            WHERE payment_id=@payment_id AND member_id=@member_id AND status='Pending';
            """, connection, transaction))
        {
            completeRenewal.Parameters.AddWithValue("payment_id", paymentId);
            completeRenewal.Parameters.AddWithValue("member_id", memberId);
            if (await completeRenewal.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("The pending renewal could not be completed.");
        }
        await using (var updateMember = new NpgsqlCommand("""
            UPDATE clubcrm.members SET membership_status='Active',
                membership_category=(SELECT category FROM clubcrm.membership_packages WHERE id=@package_id), updated_at=now()
            WHERE id=@member_id AND record_status='LIVE';
            """, connection, transaction))
        {
            updateMember.Parameters.AddWithValue("member_id", memberId);
            updateMember.Parameters.AddWithValue("package_id", packageId);
            await updateMember.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<Guid> AdjustLoyaltyAsync(MemberLoyaltyAdjustmentInput input, Guid approvedBy, CancellationToken cancellationToken = default)
    {
        if (input.PointsChange == 0) throw new InvalidOperationException("Points change cannot be zero.");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        Guid transactionId;
        await using (var command = new NpgsqlCommand("SELECT clubcrm.adjust_loyalty_points(@member_id, @points, @reason, @key);", connection, transaction))
        {
            command.Parameters.AddWithValue("member_id", input.MemberId);
            command.Parameters.AddWithValue("points", input.PointsChange);
            command.Parameters.AddWithValue("reason", input.Reason.Trim());
            command.Parameters.AddWithValue("key", input.IdempotencyKey.ToString("N"));
            transactionId = (Guid)(await command.ExecuteScalarAsync(cancellationToken) ?? throw new InvalidOperationException("PostgreSQL did not record the points adjustment."));
        }
        await using (var approval = new NpgsqlCommand("""
            UPDATE clubcrm.loyalty_transactions SET approved_by_user_id=@approved_by
            WHERE id=@id AND member_id=@member_id AND points_change=@points AND reason=@reason;
            """, connection, transaction))
        {
            approval.Parameters.AddWithValue("approved_by", approvedBy);
            approval.Parameters.AddWithValue("id", transactionId);
            approval.Parameters.AddWithValue("member_id", input.MemberId);
            approval.Parameters.AddWithValue("points", input.PointsChange);
            approval.Parameters.AddWithValue("reason", input.Reason.Trim());
            if (await approval.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("The loyalty transaction could not be linked to this member and approver.");
        }
        await transaction.CommitAsync(cancellationToken);
        return transactionId;
    }

    public async Task<Guid> RedeemRewardAsync(MemberRewardRedemptionInput input, Guid approvedBy, CancellationToken cancellationToken = default)
    {
        if (input.IdempotencyKey == Guid.Empty) throw new InvalidOperationException("A valid redemption request key is required.");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        string name;
        int cost;
        await using (var reward = new NpgsqlCommand("SELECT name, points_cost FROM clubcrm.rewards WHERE id=@reward_id AND status='Active' AND NOT is_test;", connection, transaction))
        {
            reward.Parameters.AddWithValue("reward_id", input.RewardId);
            await using var reader = await reward.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("The selected reward is unavailable.");
            name = reader.GetString(0);
            cost = reader.GetInt32(1);
        }

        var key = input.IdempotencyKey.ToString("N");
        Guid pointsTransactionId;
        await using (var points = new NpgsqlCommand("SELECT clubcrm.adjust_loyalty_points(@member_id, @points, @reason, @key);", connection, transaction))
        {
            points.Parameters.AddWithValue("member_id", input.MemberId);
            points.Parameters.AddWithValue("points", -cost);
            points.Parameters.AddWithValue("reason", $"Reward redemption: {name}");
            points.Parameters.AddWithValue("key", key);
            pointsTransactionId = (Guid)(await points.ExecuteScalarAsync(cancellationToken) ?? throw new InvalidOperationException("PostgreSQL did not deduct reward points."));
        }

        await using (var approval = new NpgsqlCommand("""
            UPDATE clubcrm.loyalty_transactions SET approved_by_user_id=@approved_by
            WHERE id=@id AND member_id=@member_id AND points_change=-@cost AND reason=@reason;
            """, connection, transaction))
        {
            approval.Parameters.AddWithValue("approved_by", approvedBy);
            approval.Parameters.AddWithValue("id", pointsTransactionId);
            approval.Parameters.AddWithValue("member_id", input.MemberId);
            approval.Parameters.AddWithValue("cost", cost);
            approval.Parameters.AddWithValue("reason", $"Reward redemption: {name}");
            if (await approval.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("The reward redemption key is already associated with a different points operation.");
        }

        var redemptionId = Guid.NewGuid();
        await using (var redemption = new NpgsqlCommand("""
            INSERT INTO clubcrm.reward_redemptions
                (id, member_id, reward_id, points_spent, idempotency_key, approved_by_user_id)
            VALUES (@id, @member_id, @reward_id, @points, @key, @approved_by);
            """, connection, transaction))
        {
            redemption.Parameters.AddWithValue("id", redemptionId);
            redemption.Parameters.AddWithValue("member_id", input.MemberId);
            redemption.Parameters.AddWithValue("reward_id", input.RewardId);
            redemption.Parameters.AddWithValue("points", cost);
            redemption.Parameters.AddWithValue("key", key);
            redemption.Parameters.AddWithValue("approved_by", approvedBy);
            await redemption.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return redemptionId;
    }

    public async Task<Guid> RecordTicketsAsync(MemberTicketLedgerInput input, Guid approvedBy, CancellationToken cancellationToken = default)
    {
        if (input.Operation is not ("Earned" or "Redeemed" or "Expired"))
            throw new InvalidOperationException("Select Earned, Redeemed, or Expired.");
        var id = Guid.NewGuid();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var lockMember = new NpgsqlCommand("SELECT id FROM clubcrm.members WHERE id=@member_id AND record_status='LIVE' FOR UPDATE;", connection, transaction))
        {
            lockMember.Parameters.AddWithValue("member_id", input.MemberId);
            if (await lockMember.ExecuteScalarAsync(cancellationToken) is null)
                throw new InvalidOperationException("The requested member does not exist.");
        }
        if (input.Operation != "Earned")
        {
            await using var available = new NpgsqlCommand("""
                SELECT COALESCE(sum(CASE operation WHEN 'Earned' THEN quantity ELSE -quantity END), 0)
                FROM clubcrm.member_ticket_ledger WHERE member_id=@member_id AND is_electronic=@electronic;
                """, connection, transaction);
            available.Parameters.AddWithValue("member_id", input.MemberId);
            available.Parameters.AddWithValue("electronic", input.IsElectronic);
            var balance = (long)(await available.ExecuteScalarAsync(cancellationToken) ?? 0L);
            if (balance < input.Quantity)
                throw new InvalidOperationException("The member does not have enough tickets in the selected ticket balance.");
        }
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.member_ticket_ledger
                (id, member_id, quantity, is_electronic, operation, reason, idempotency_key, approved_by_user_id)
            VALUES (@id, @member_id, @quantity, @electronic, @operation, @reason, @key, @approved_by);
            """, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("member_id", input.MemberId);
        command.Parameters.AddWithValue("quantity", input.Quantity);
        command.Parameters.AddWithValue("electronic", input.IsElectronic);
        command.Parameters.AddWithValue("operation", input.Operation);
        command.Parameters.AddWithValue("reason", input.Reason.Trim());
        command.Parameters.AddWithValue("key", input.IdempotencyKey.ToString("N"));
        command.Parameters.AddWithValue("approved_by", approvedBy);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return id;
    }
}
