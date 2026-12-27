using CrmApp.Models;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public sealed class ContactStore(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<Contact>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT member.id, member.full_name, member.email, member.company, member.phone, member.notes,
                   member.created_at, member.member_number,
                   COALESCE(membership.category, member.membership_category),
                   member.membership_status,
                   member.address_line_1, member.address_line_2, member.city, member.state_province,
                   member.postal_code, member.country_code, member.birthday, member.gamer_pass_card,
                   member.card_created_date, member.gaming_tier, member.enable_sms, member.enable_email,
                   member.enable_push, member.enable_door_access,
                   COALESCE(loyalty.balance, 0), COALESCE(ticket_totals.total_tickets, 0),
                   COALESCE(ticket_totals.total_e_tickets, 0)
            FROM clubcrm.members AS member
            LEFT JOIN LATERAL (
                SELECT category, status FROM clubcrm.memberships
                WHERE member_id = member.id ORDER BY created_at DESC LIMIT 1
            ) AS membership ON true
            LEFT JOIN clubcrm.loyalty_accounts AS loyalty ON loyalty.member_id = member.id
            LEFT JOIN LATERAL (
                SELECT sum(CASE operation WHEN 'Earned' THEN quantity WHEN 'AdjustmentCredit' THEN quantity
                                          WHEN 'Redeemed' THEN -quantity WHEN 'Expired' THEN -quantity
                                          WHEN 'AdjustmentDebit' THEN -quantity ELSE 0 END) AS total_tickets,
                       sum(CASE WHEN is_electronic THEN
                           CASE operation WHEN 'Earned' THEN quantity WHEN 'AdjustmentCredit' THEN quantity
                                          WHEN 'Redeemed' THEN -quantity WHEN 'Expired' THEN -quantity
                                          WHEN 'AdjustmentDebit' THEN -quantity ELSE 0 END
                           ELSE 0 END) AS total_e_tickets
                FROM clubcrm.member_ticket_ledger WHERE member_id = member.id
            ) AS ticket_totals ON true
            WHERE member.record_status = 'LIVE'
            ORDER BY member.created_at DESC;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var contacts = new List<Contact>();
        while (await reader.ReadAsync(cancellationToken))
        {
            contacts.Add(ReadContact(reader));
        }

        return contacts;
    }

    public async Task<IReadOnlyList<MemberExportRecord>> GetExportRecordsAsync(
        string? search, CancellationToken cancellationToken = default)
    {
        var normalizedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT member.member_number, member.full_name, member.email, member.company, member.phone,
                   member.address_line_1, member.address_line_2, member.city, member.state_province,
                   member.postal_code, member.country_code, member.birthday, member.gamer_pass_card,
                   member.card_created_date, member.gaming_tier, member.enable_sms, member.enable_email,
                   member.enable_push, member.enable_door_access, member.notes, member.created_at
            FROM clubcrm.members AS member
            WHERE member.record_status = 'LIVE'
              AND (@search IS NULL
                   OR position(lower(@search) in lower(member.full_name)) > 0
                   OR position(lower(@search) in lower(COALESCE(member.email, ''))) > 0
                   OR position(lower(@search) in lower(COALESCE(member.phone, ''))) > 0
                   OR position(lower(@search) in lower(COALESCE(member.company, ''))) > 0)
            ORDER BY member.created_at DESC, member.member_number;
            """, connection);
        command.Parameters.AddWithValue("search", NpgsqlDbType.Varchar, (object?)normalizedSearch ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var records = new List<MemberExportRecord>();
        while (await reader.ReadAsync(cancellationToken))
        {
            records.Add(new MemberExportRecord(
                reader.GetString(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                reader.IsDBNull(8) ? string.Empty : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? string.Empty : reader.GetString(10).Trim(),
                reader.IsDBNull(11) ? null : reader.GetFieldValue<DateOnly>(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.IsDBNull(13) ? null : reader.GetFieldValue<DateOnly>(13),
                reader.IsDBNull(14) ? null : reader.GetString(14),
                reader.GetBoolean(15), reader.GetBoolean(16), reader.GetBoolean(17), reader.GetBoolean(18),
                reader.IsDBNull(19) ? null : reader.GetString(19),
                reader.GetFieldValue<DateTimeOffset>(20)));
        }

        return records;
    }

    public async Task RecordMemberExportAsync(Guid actorId, int recordCount, bool searchApplied,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.audit_logs (table_name, record_id, operation, data)
            VALUES ('members-export', NULL, 'EXPORT',
                    jsonb_build_object('actor_user_id', @actor_id, 'record_count', @record_count,
                                       'search_filter_applied', @search_applied));
            """, connection, transaction);
        command.Parameters.AddWithValue("actor_id", actorId);
        command.Parameters.AddWithValue("record_count", recordCount);
        command.Parameters.AddWithValue("search_applied", searchApplied);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<Contact?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT member.id, member.full_name, member.email, member.company, member.phone, member.notes,
                   member.created_at, member.member_number,
                   COALESCE(membership.category, member.membership_category),
                   member.membership_status,
                   member.address_line_1, member.address_line_2, member.city, member.state_province,
                   member.postal_code, member.country_code, member.birthday, member.gamer_pass_card,
                   member.card_created_date, member.gaming_tier, member.enable_sms, member.enable_email,
                   member.enable_push, member.enable_door_access,
                   COALESCE(loyalty.balance, 0), COALESCE(ticket_totals.total_tickets, 0),
                   COALESCE(ticket_totals.total_e_tickets, 0)
            FROM clubcrm.members AS member
            LEFT JOIN LATERAL (
                SELECT category, status FROM clubcrm.memberships
                WHERE member_id = member.id ORDER BY created_at DESC LIMIT 1
            ) AS membership ON true
            LEFT JOIN clubcrm.loyalty_accounts AS loyalty ON loyalty.member_id = member.id
            LEFT JOIN LATERAL (
                SELECT sum(CASE operation WHEN 'Earned' THEN quantity WHEN 'AdjustmentCredit' THEN quantity
                                          WHEN 'Redeemed' THEN -quantity WHEN 'Expired' THEN -quantity
                                          WHEN 'AdjustmentDebit' THEN -quantity ELSE 0 END) AS total_tickets,
                       sum(CASE WHEN is_electronic THEN
                           CASE operation WHEN 'Earned' THEN quantity WHEN 'AdjustmentCredit' THEN quantity
                                          WHEN 'Redeemed' THEN -quantity WHEN 'Expired' THEN -quantity
                                          WHEN 'AdjustmentDebit' THEN -quantity ELSE 0 END
                           ELSE 0 END) AS total_e_tickets
                FROM clubcrm.member_ticket_ledger WHERE member_id = member.id
            ) AS ticket_totals ON true
            WHERE member.id = @id AND member.record_status = 'LIVE';
            """, connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadContact(reader) : null;
    }

    public async Task<bool> EmailExistsAsync(string? email, Guid? excludingId = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (
                SELECT 1 FROM clubcrm.members
                WHERE record_status = 'LIVE' AND lower(email) = lower(@email)
                  AND (@excluding_id IS NULL OR id <> @excluding_id)
            );
            """, connection);
        command.Parameters.AddWithValue("email", email.Trim());
        command.Parameters.AddWithValue("excluding_id", NpgsqlDbType.Uuid, (object?)excludingId ?? DBNull.Value);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    public async Task<bool> PhoneExistsAsync(string? phone, Guid? excludingId = null, CancellationToken cancellationToken = default)
    {
        var normalizedPhone = string.IsNullOrWhiteSpace(phone)
            ? string.Empty
            : new string(phone.Where(char.IsDigit).ToArray());
        if (normalizedPhone.Length == 0)
        {
            return false;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (
                SELECT 1 FROM clubcrm.members
                WHERE record_status = 'LIVE'
                  AND regexp_replace(coalesce(phone, ''), '[^0-9]', '', 'g') = @phone
                  AND (@excluding_id IS NULL OR id <> @excluding_id)
            );
            """, connection);
        command.Parameters.AddWithValue("phone", normalizedPhone);
        command.Parameters.AddWithValue("excluding_id", NpgsqlDbType.Uuid, (object?)excludingId ?? DBNull.Value);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    public async Task AddAsync(Contact contact, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        contact.Id = Guid.NewGuid();
        contact.Email = NormalizeOptional(contact.Email);
        contact.Company = NormalizeOptional(contact.Company);
        contact.AddressLine2 = NormalizeOptional(contact.AddressLine2);
        contact.GamerPassCard = NormalizeOptional(contact.GamerPassCard);
        contact.GamingTier = NormalizeOptional(contact.GamingTier);
        contact.Notes = NormalizeOptional(contact.Notes);

        await using (var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.members
                (id, member_number, full_name, email, company, phone, notes,
                 address_line_1, address_line_2, city, state_province, postal_code, country_code,
                 birthday, gamer_pass_card, card_created_date, gaming_tier,
                 enable_sms, enable_email, enable_push, enable_door_access,
                 membership_status, joined_at)
            VALUES (@id, 'CLUB-' || lpad(nextval('clubcrm.member_number_seq')::text, 8, '0'),
                    @name, @email, @company, @phone, @notes,
                    @address_line_1, @address_line_2, @city, @state_province, @postal_code, @country_code,
                    @birthday, @gamer_pass_card, @card_created_date, @gaming_tier,
                    @enable_sms, @enable_email, @enable_push, @enable_door_access,
                    @membership_status, now())
            RETURNING member_number, created_at;
            """, connection, transaction))
        {
            AddContactParameters(command, contact);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("PostgreSQL did not return the saved member record.");
            }

            contact.MemberNumber = reader.GetString(0);
            contact.CreatedAt = reader.GetFieldValue<DateTimeOffset>(1);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> UpdateAsync(Contact contact, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE clubcrm.members
            SET full_name = @name, email = @email, company = @company,
                phone = @phone, notes = @notes,
                address_line_1 = @address_line_1, address_line_2 = @address_line_2,
                city = @city, state_province = @state_province, postal_code = @postal_code,
                country_code = @country_code, birthday = @birthday,
                gamer_pass_card = @gamer_pass_card, card_created_date = @card_created_date,
                gaming_tier = @gaming_tier, membership_status = @membership_status,
                enable_sms = @enable_sms, enable_email = @enable_email,
                    enable_push = @enable_push, enable_door_access = @enable_door_access, updated_at = now()
                WHERE id = @id AND record_status = 'LIVE';
            """, connection);
        AddContactParameters(command, contact);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var memberCheck = new NpgsqlCommand(
            "SELECT 1 FROM clubcrm.members WHERE id=@id AND record_status='LIVE' FOR UPDATE;", connection, transaction))
        {
            memberCheck.Parameters.AddWithValue("id", id);
            if (await memberCheck.ExecuteScalarAsync(cancellationToken) is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }
        await using (var membershipCommand = new NpgsqlCommand("""
            UPDATE clubcrm.memberships SET status = 'Cancelled'
            WHERE member_id = @id AND status <> 'Cancelled';
            """, connection, transaction))
        {
            membershipCommand.Parameters.AddWithValue("id", id);
            await membershipCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using         var memberCommand = new NpgsqlCommand("""
             UPDATE clubcrm.members SET membership_status = 'Inactive', updated_at = now()
             WHERE id = @id AND record_status = 'LIVE' AND membership_status <> 'Inactive';

            """, connection, transaction);
        memberCommand.Parameters.AddWithValue("id", id);
        var updated = await memberCommand.ExecuteNonQueryAsync(cancellationToken) == 1;
        await transaction.CommitAsync(cancellationToken);
        return updated;
    }

    private static Contact ReadContact(NpgsqlDataReader reader) => new()
    {
        Id = reader.GetGuid(0),
        Name = reader.GetString(1),
        Email = reader.IsDBNull(2) ? null : reader.GetString(2),
        Company = reader.IsDBNull(3) ? null : reader.GetString(3),
        Phone = reader.IsDBNull(4) ? null : reader.GetString(4),
        Notes = reader.IsDBNull(5) ? null : reader.GetString(5),
        CreatedAt = reader.GetFieldValue<DateTimeOffset>(6),
        MemberNumber = reader.GetString(7),
        MembershipCategory = reader.IsDBNull(8) ? null : reader.GetString(8),
        MembershipStatus = reader.GetString(9),
        AddressLine1 = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
        AddressLine2 = reader.IsDBNull(11) ? null : reader.GetString(11),
        City = reader.IsDBNull(12) ? string.Empty : reader.GetString(12),
        StateProvince = reader.IsDBNull(13) ? string.Empty : reader.GetString(13),
        PostalCode = reader.IsDBNull(14) ? string.Empty : reader.GetString(14),
        CountryCode = reader.IsDBNull(15) ? string.Empty : reader.GetString(15).Trim(),
        Birthday = reader.IsDBNull(16) ? null : reader.GetFieldValue<DateOnly>(16),
        GamerPassCard = reader.IsDBNull(17) ? null : reader.GetString(17),
        CardCreatedDate = reader.IsDBNull(18) ? null : reader.GetFieldValue<DateOnly>(18),
        GamingTier = reader.IsDBNull(19) ? null : reader.GetString(19),
        EnableSms = reader.GetBoolean(20),
        EnableEmail = reader.GetBoolean(21),
        EnablePush = reader.GetBoolean(22),
        EnableDoorAccess = reader.GetBoolean(23),
        LoyaltyPoints = reader.GetInt32(24),
        TotalTickets = reader.GetInt64(25),
        TotalETickets = reader.GetInt64(26)
    };

    private static void AddContactParameters(NpgsqlCommand command, Contact contact)
    {
        command.Parameters.AddWithValue("id", contact.Id);
        command.Parameters.AddWithValue("name", contact.Name.Trim());
        command.Parameters.AddWithValue("email", NpgsqlDbType.Varchar, (object?)NormalizeOptional(contact.Email) ?? DBNull.Value);
        command.Parameters.AddWithValue("company", NpgsqlDbType.Varchar, (object?)NormalizeOptional(contact.Company) ?? DBNull.Value);
        command.Parameters.AddWithValue("phone", NpgsqlDbType.Varchar, (object?)NormalizeOptional(contact.Phone) ?? DBNull.Value);
        command.Parameters.AddWithValue("notes", NpgsqlDbType.Varchar, (object?)NormalizeOptional(contact.Notes) ?? DBNull.Value);
        command.Parameters.AddWithValue("address_line_1", contact.AddressLine1.Trim());
        command.Parameters.AddWithValue("address_line_2", NpgsqlDbType.Varchar, (object?)NormalizeOptional(contact.AddressLine2) ?? DBNull.Value);
        command.Parameters.AddWithValue("city", contact.City.Trim());
        command.Parameters.AddWithValue("state_province", contact.StateProvince.Trim());
        command.Parameters.AddWithValue("postal_code", contact.PostalCode.Trim());
        command.Parameters.AddWithValue("country_code", contact.CountryCode.Trim());
        command.Parameters.AddWithValue("birthday", NpgsqlDbType.Date, (object?)contact.Birthday ?? DBNull.Value);
        command.Parameters.AddWithValue("gamer_pass_card", NpgsqlDbType.Varchar, (object?)NormalizeOptional(contact.GamerPassCard) ?? DBNull.Value);
        command.Parameters.AddWithValue("card_created_date", NpgsqlDbType.Date, (object?)contact.CardCreatedDate ?? DBNull.Value);
        command.Parameters.AddWithValue("gaming_tier", NpgsqlDbType.Varchar, (object?)NormalizeOptional(contact.GamingTier) ?? DBNull.Value);
        command.Parameters.AddWithValue("membership_status", contact.MembershipStatus);
        command.Parameters.AddWithValue("enable_sms", contact.EnableSms);
        command.Parameters.AddWithValue("enable_email", contact.EnableEmail);
        command.Parameters.AddWithValue("enable_push", contact.EnablePush);
        command.Parameters.AddWithValue("enable_door_access", contact.EnableDoorAccess);
    }

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
