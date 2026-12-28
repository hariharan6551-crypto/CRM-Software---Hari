using System.Net;
using System.Text.Json;
using CrmApp.Models;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public sealed class AccessControlStore(NpgsqlDataSource dataSource, IPasswordHasher<ClubUser> passwordHasher)
{
    public async Task<bool> IsAuthorizedAsync(Guid userId, string moduleSlug, string action, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT EXISTS (
                SELECT 1
                FROM clubcrm.users AS user_record
                JOIN clubcrm.module_catalog AS module ON module.slug = @module AND module.is_active
                JOIN clubcrm.permissions AS permission
                  ON permission.code = @permission_code AND permission.is_active
                LEFT JOIN clubcrm.user_permissions AS override
                  ON override.user_id = user_record.id
                 AND override.permission_id = permission.id
                 AND override.is_active
                WHERE user_record.id = @user_id
                  AND user_record.is_active
                  AND CASE
                    WHEN @module = 'users-access' THEN EXISTS (
                        SELECT 1 FROM clubcrm.user_roles AS ur
                        JOIN clubcrm.roles AS role ON role.id = ur.role_id AND role.is_active
                        WHERE ur.user_id = user_record.id AND role.name = 'Super Administrator')
                    WHEN EXISTS (
                        SELECT 1 FROM clubcrm.user_roles AS ur
                        JOIN clubcrm.roles AS role ON role.id = ur.role_id AND role.is_active
                        WHERE ur.user_id = user_record.id AND role.name = 'Super Administrator') THEN true
                    WHEN @module IN ('members', 'memberships', 'payments-finance', 'rewards', 'member-engagement', 'campaigns', 'procurement')
                      AND user_record.restrict_to_assigned_venues THEN false
                    WHEN @action IN ('delete', 'manage') AND NOT EXISTS (
                        SELECT 1 FROM clubcrm.user_roles AS ur
                        JOIN clubcrm.roles AS role ON role.id = ur.role_id AND role.is_active
                        WHERE ur.user_id = user_record.id AND role.name = 'Administrator') THEN false
                    ELSE COALESCE(override.is_allowed,
                        EXISTS (
                            SELECT 1 FROM clubcrm.user_roles AS ur
                            JOIN clubcrm.roles AS role ON role.id = ur.role_id AND role.is_active
                            JOIN clubcrm.role_permissions AS rp ON rp.role_id = role.id
                            WHERE ur.user_id = user_record.id AND rp.permission_id = permission.id))
                  END
            );
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("user_id", userId);
        command.Parameters.AddWithValue("module", moduleSlug);
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("permission_code", $"{moduleSlug}.{action}");
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    public async Task<IReadOnlyList<NavigationModule>> GetVisibleModulesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT module.slug, module.title
            FROM clubcrm.module_catalog AS module
            JOIN clubcrm.permissions AS permission
              ON permission.code = module.slug || '.view' AND permission.is_active
            JOIN clubcrm.users AS user_record ON user_record.id = @user_id AND user_record.is_active
            LEFT JOIN clubcrm.user_permissions AS override
              ON override.user_id = user_record.id
             AND override.permission_id = permission.id
             AND override.is_active
            WHERE module.is_active
              AND CASE
                WHEN EXISTS (
                    SELECT 1 FROM clubcrm.user_roles AS ur
                    JOIN clubcrm.roles AS role ON role.id = ur.role_id AND role.is_active
                    WHERE ur.user_id = user_record.id AND role.name = 'Super Administrator') THEN true
                WHEN module.slug IN ('members', 'memberships', 'payments-finance', 'rewards', 'member-engagement', 'campaigns')
                  AND user_record.restrict_to_assigned_venues THEN false
                ELSE COALESCE(override.is_allowed,
                    EXISTS (
                        SELECT 1 FROM clubcrm.user_roles AS ur
                        JOIN clubcrm.roles AS role ON role.id = ur.role_id AND role.is_active
                        JOIN clubcrm.role_permissions AS rp ON rp.role_id = role.id
                        WHERE ur.user_id = user_record.id AND rp.permission_id = permission.id))
              END
            ORDER BY CASE module.slug
                WHEN 'dashboard' THEN 0 WHEN 'organization' THEN 1 WHEN 'venues' THEN 2
                WHEN 'members' THEN 3 WHEN 'memberships' THEN 4 WHEN 'gaming-stations' THEN 5
                WHEN 'bookings' THEN 6 WHEN 'gaming-sessions' THEN 7 WHEN 'tickets-events' THEN 8
                WHEN 'rewards' THEN 9 WHEN 'promotions' THEN 10 WHEN 'campaigns' THEN 11
                WHEN 'payments-finance' THEN 12 WHEN 'customer-support' THEN 13 WHEN 'employees' THEN 14 WHEN 'workforce' THEN 15 WHEN 'member-engagement' THEN 16
                WHEN 'inventory' THEN 16 WHEN 'pos' THEN 17 WHEN 'member-engagement' THEN 18 WHEN 'reports-analytics' THEN 19 WHEN 'website-cms' THEN 19 WHEN 'users-access' THEN 20
                WHEN 'settings' THEN 18 ELSE 100 END, module.title;
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("user_id", userId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var modules = new List<NavigationModule>();
        while (await reader.ReadAsync(cancellationToken))
        {
            modules.Add(new NavigationModule(reader.GetString(0), reader.GetString(1)));
        }

        return modules;
    }

    public async Task<IReadOnlyList<ManagedUser>> GetUsersAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT user_record.id, user_record.display_name, user_record.email,
                   COALESCE(user_role.name, 'Unassigned'), user_record.is_active, user_record.created_at
            FROM clubcrm.users AS user_record
            LEFT JOIN LATERAL (
                SELECT role.name FROM clubcrm.user_roles AS ur
                JOIN clubcrm.roles AS role ON role.id = ur.role_id
                WHERE ur.user_id = user_record.id
                ORDER BY CASE role.name WHEN 'Super Administrator' THEN 0 WHEN 'Administrator' THEN 1 ELSE 2 END, role.name
                LIMIT 1
            ) AS user_role ON true
            ORDER BY user_record.created_at, user_record.display_name;
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var users = new List<ManagedUser>();
        while (await reader.ReadAsync(cancellationToken))
        {
            users.Add(new ManagedUser(reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetBoolean(4), reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return users;
    }

    public async Task<IReadOnlyList<ManagedRole>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id, name, is_active FROM clubcrm.roles ORDER BY name", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var roles = new List<ManagedRole>();
        while (await reader.ReadAsync(cancellationToken))
        {
            roles.Add(new ManagedRole(reader.GetGuid(0), reader.GetString(1), reader.GetBoolean(2)));
        }

        return roles;
    }

    public async Task<IReadOnlyList<ManagedPermission>> GetRolePermissionsAsync(string roleName, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT permission.id, module.slug, module.title,
                   split_part(permission.code, '.', 2), permission.code,
                   role_permission.permission_id IS NOT NULL
            FROM clubcrm.permissions AS permission
            JOIN clubcrm.module_catalog AS module ON module.slug = split_part(permission.code, '.', 1)
            LEFT JOIN clubcrm.roles AS role ON role.name = @role_name AND role.is_active
            LEFT JOIN clubcrm.role_permissions AS role_permission
              ON role_permission.role_id = role.id AND role_permission.permission_id = permission.id
            WHERE permission.is_active AND module.is_active
            ORDER BY module.title, split_part(permission.code, '.', 2);
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("role_name", roleName);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var permissions = new List<ManagedPermission>();
        while (await reader.ReadAsync(cancellationToken))
        {
            permissions.Add(new ManagedPermission(reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetBoolean(5)));
        }

        return permissions;
    }

    public async Task CreateUserAsync(CreateUserModel model, Guid actorId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var roleId = await GetAssignableRoleIdAsync(connection, transaction, model.RoleName, cancellationToken);
        var user = new ClubUser
        {
            Id = Guid.NewGuid(),
            Email = UserStore.NormalizeEmail(model.Email),
            DisplayName = model.DisplayName.Trim(),
            IsActive = true
        };
        user.PasswordHash = passwordHasher.HashPassword(user, model.Password);

        await using (var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.users (id, email, password_hash, display_name, is_active)
            VALUES (@id, @email, @password, @name, true);
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("id", user.Id);
            command.Parameters.AddWithValue("email", user.Email);
            command.Parameters.AddWithValue("password", user.PasswordHash);
            command.Parameters.AddWithValue("name", user.DisplayName);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(
            "INSERT INTO clubcrm.user_roles (user_id, role_id) VALUES (@user_id, @role_id)", connection, transaction))
        {
            command.Parameters.AddWithValue("user_id", user.Id);
            command.Parameters.AddWithValue("role_id", roleId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await WriteAuditAsync(connection, transaction, actorId, user.Id, "INSERT", "user", user.Email, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task UpdateUserAsync(EditUserModel model, Guid actorId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var currentRoles = new List<string>();
        await using (var roleCommand = new NpgsqlCommand("""
            SELECT role.name FROM clubcrm.user_roles AS ur
            JOIN clubcrm.roles AS role ON role.id = ur.role_id
            WHERE ur.user_id = @id FOR UPDATE OF ur;
            """, connection, transaction))
        {
            roleCommand.Parameters.AddWithValue("id", model.Id);
            await using var reader = await roleCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                currentRoles.Add(reader.GetString(0));
            }
        }

        if (currentRoles.Count == 0)
        {
            throw new KeyNotFoundException("The selected user was not found or has no role.");
        }

        var isProtectedAdministrator = currentRoles.Contains("Super Administrator", StringComparer.Ordinal);
        if (isProtectedAdministrator &&
            (model.RoleName != "Super Administrator" || !model.IsActive || model.DisplayName.Trim() != "Hari"))
        {
            throw new InvalidOperationException("Hari's Super Administrator account cannot be deactivated, renamed, or demoted.");
        }

        if (currentRoles.Contains("Super Administrator", StringComparer.Ordinal) && model.RoleName != "Super Administrator")
        {
            await EnsureAnotherSuperAdministratorAsync(connection, transaction, model.Id, cancellationToken);
        }

        var roleId = await GetAssignableRoleIdAsync(connection, transaction, model.RoleName, cancellationToken, isProtectedAdministrator);
        await using (var updateCommand = new NpgsqlCommand("""
            UPDATE clubcrm.users
            SET email = @email, display_name = @name, is_active = @active
            WHERE id = @id;
            """, connection, transaction))
        {
            updateCommand.Parameters.AddWithValue("id", model.Id);
            updateCommand.Parameters.AddWithValue("email", UserStore.NormalizeEmail(model.Email));
            updateCommand.Parameters.AddWithValue("name", model.DisplayName.Trim());
            updateCommand.Parameters.AddWithValue("active", model.IsActive);
            if (await updateCommand.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                throw new KeyNotFoundException("The selected user does not exist.");
            }
        }

        await using (var deleteRolesCommand = new NpgsqlCommand(
            "DELETE FROM clubcrm.user_roles WHERE user_id = @id", connection, transaction))
        {
            deleteRolesCommand.Parameters.AddWithValue("id", model.Id);
            await deleteRolesCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var insertRoleCommand = new NpgsqlCommand(
            "INSERT INTO clubcrm.user_roles (user_id, role_id) VALUES (@user_id, @role_id)", connection, transaction))
        {
            insertRoleCommand.Parameters.AddWithValue("user_id", model.Id);
            insertRoleCommand.Parameters.AddWithValue("role_id", roleId);
            await insertRoleCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await WriteAuditAsync(connection, transaction, actorId, model.Id, "UPDATE", "user", model.RoleName, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ResetPasswordAsync(Guid userId, string password, Guid actorId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var user = new ClubUser();
        await using (var command = new NpgsqlCommand("""
            SELECT id, email, display_name, is_active, password_hash
            FROM clubcrm.users WHERE id = @id FOR UPDATE;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("id", userId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new KeyNotFoundException("The selected user does not exist.");
            }

            user.Id = reader.GetGuid(0);
            user.Email = reader.GetString(1);
            user.DisplayName = reader.GetString(2);
            user.IsActive = reader.GetBoolean(3);
            user.PasswordHash = reader.GetString(4);
        }

        user.PasswordHash = passwordHasher.HashPassword(user, password);
        await using (var command = new NpgsqlCommand(
            "UPDATE clubcrm.users SET password_hash = @password WHERE id = @id", connection, transaction))
        {
            command.Parameters.AddWithValue("id", user.Id);
            command.Parameters.AddWithValue("password", user.PasswordHash);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await WriteAuditAsync(connection, transaction, actorId, userId, "UPDATE", "password-reset", user.Email, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SetRolePermissionsAsync(string roleName, IReadOnlyCollection<string> permissionCodes, Guid actorId, CancellationToken cancellationToken = default)
    {
        var requested = permissionCodes.Distinct(StringComparer.Ordinal).ToArray();
        if (roleName is not ("Administrator" or "Super Administrator"))
        {
            if (requested.Any(code => !code.EndsWith(".view", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("Non-administrator roles may only be granted view permissions.");
            }
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        Guid roleId;
        await using (var roleCommand = new NpgsqlCommand(
            "SELECT id FROM clubcrm.roles WHERE name = @name AND is_active FOR UPDATE", connection, transaction))
        {
            roleCommand.Parameters.AddWithValue("name", roleName);
            var roleResult = await roleCommand.ExecuteScalarAsync(cancellationToken);
            roleId = roleResult is Guid id ? id : throw new KeyNotFoundException("The selected role is unavailable.");
        }

        await using (var permissionCheck = new NpgsqlCommand("""
            SELECT count(*) FROM clubcrm.permissions
            WHERE code = ANY(@codes) AND is_active;
            """, connection, transaction))
        {
            permissionCheck.Parameters.AddWithValue("codes", requested);
            var found = (long)(await permissionCheck.ExecuteScalarAsync(cancellationToken) ?? 0L);
            if (found != requested.Length)
            {
                throw new InvalidOperationException("One or more selected permissions are inactive or unknown.");
            }
        }

        await using (var deleteCommand = new NpgsqlCommand(
            "DELETE FROM clubcrm.role_permissions WHERE role_id = @role_id", connection, transaction))
        {
            deleteCommand.Parameters.AddWithValue("role_id", roleId);
            await deleteCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var addCommand = new NpgsqlCommand("""
            INSERT INTO clubcrm.role_permissions (role_id, permission_id)
            SELECT @role_id, id FROM clubcrm.permissions
            WHERE code = ANY(@codes) AND is_active
            ON CONFLICT DO NOTHING;
            """, connection, transaction))
        {
            addCommand.Parameters.AddWithValue("role_id", roleId);
            addCommand.Parameters.AddWithValue("codes", requested);
            await addCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        var auditDetails = JsonSerializer.Serialize(new { roleName, permissionCodes = requested });
        await WriteAuditAsync(connection, transaction, actorId, roleId, "UPDATE", "role-permissions", auditDetails, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ManagedModule>> GetModulesForAdminAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT slug, title, is_active FROM clubcrm.module_catalog ORDER BY title", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var modules = new List<ManagedModule>();
        while (await reader.ReadAsync(cancellationToken))
        {
            modules.Add(new ManagedModule(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2)));
        }

        return modules;
    }

    public async Task SetModuleActiveAsync(string moduleSlug, bool isActive, Guid actorId, CancellationToken cancellationToken = default)
    {
        if (moduleSlug == "dashboard" && !isActive)
        {
            throw new InvalidOperationException("The dashboard cannot be disabled because it is required for administrator access.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("UPDATE clubcrm.module_catalog SET is_active = @active WHERE slug = @slug", connection, transaction);
        command.Parameters.AddWithValue("active", isActive);
        command.Parameters.AddWithValue("slug", moduleSlug);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new KeyNotFoundException("The selected module does not exist.");
        }

        await WriteAuditAsync(connection, transaction, actorId, Guid.Empty, "UPDATE", "module-catalog", $"{moduleSlug}:{isActive}", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task CreateRoleAsync(string roleName, Guid actorId, CancellationToken cancellationToken = default)
    {
        var normalizedName = roleName.Trim();
        if (normalizedName is "Super Administrator" or "Administrator")
        {
            throw new InvalidOperationException("The built-in administrator roles cannot be recreated.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var roleId = Guid.NewGuid();
        await using (var roleCommand = new NpgsqlCommand(
            "INSERT INTO clubcrm.roles (id, name, is_active) VALUES (@id, @name, true)", connection, transaction))
        {
            roleCommand.Parameters.AddWithValue("id", roleId);
            roleCommand.Parameters.AddWithValue("name", normalizedName);
            await roleCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var permissionCommand = new NpgsqlCommand("""
            INSERT INTO clubcrm.role_permissions (role_id, permission_id)
            SELECT @role_id, permission.id
            FROM clubcrm.permissions AS permission
            JOIN clubcrm.module_catalog AS module ON module.slug = split_part(permission.code, '.', 1) AND module.is_active
            WHERE permission.is_active AND permission.code LIKE '%.view'
              AND module.slug NOT IN ('users-access', 'settings')
            ON CONFLICT DO NOTHING;
            """, connection, transaction))
        {
            permissionCommand.Parameters.AddWithValue("role_id", roleId);
            await permissionCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await WriteAuditAsync(connection, transaction, actorId, roleId, "INSERT", "role", normalizedName, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ManagedPermission>> GetUserPermissionMatrixAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT permission.id, module.slug, module.title, split_part(permission.code, '.', 2), permission.code,
                   COALESCE(user_permission.is_allowed,
                       EXISTS (SELECT 1 FROM clubcrm.user_roles AS ur
                               JOIN clubcrm.role_permissions AS rp ON rp.role_id = ur.role_id
                               WHERE ur.user_id = @user_id AND rp.permission_id = permission.id))
            FROM clubcrm.permissions AS permission
            JOIN clubcrm.module_catalog AS module ON module.slug = split_part(permission.code, '.', 1)
            LEFT JOIN clubcrm.user_permissions AS user_permission
              ON user_permission.user_id = @user_id
             AND user_permission.permission_id = permission.id
             AND user_permission.is_active
            WHERE permission.is_active AND module.is_active
            ORDER BY module.title, split_part(permission.code, '.', 2);
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("user_id", userId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var permissions = new List<ManagedPermission>();
        while (await reader.ReadAsync(cancellationToken))
        {
            permissions.Add(new ManagedPermission(reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetBoolean(5)));
        }

        return permissions;
    }

    public async Task SetUserPermissionOverridesAsync(Guid userId, IReadOnlyCollection<string> allowedCodes,
        IReadOnlyCollection<string> deniedCodes, Guid actorId, CancellationToken cancellationToken = default)
    {
        var allowed = allowedCodes.Distinct(StringComparer.Ordinal).ToArray();
        var denied = deniedCodes.Distinct(StringComparer.Ordinal).ToArray();
        if (allowed.Intersect(denied, StringComparer.Ordinal).Any())
        {
            throw new InvalidOperationException("A permission cannot be both granted and denied.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        bool isAdministrator;
        await using (var userCommand = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM clubcrm.users WHERE id = @user_id),
                   EXISTS (
                SELECT 1 FROM clubcrm.user_roles AS ur
                JOIN clubcrm.roles AS role ON role.id = ur.role_id AND role.is_active
                WHERE ur.user_id = @user_id AND role.name = 'Administrator'),
                   EXISTS (
                SELECT 1 FROM clubcrm.user_roles AS ur
                JOIN clubcrm.roles AS role ON role.id = ur.role_id AND role.is_active
                WHERE ur.user_id = @user_id AND role.name = 'Super Administrator');
            """, connection, transaction))
        {
            userCommand.Parameters.AddWithValue("user_id", userId);
            await using var reader = await userCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken) || !reader.GetBoolean(0))
            {
                throw new KeyNotFoundException("The selected user does not exist.");
            }

            isAdministrator = reader.GetBoolean(1) || reader.GetBoolean(2);
            if (reader.GetBoolean(2))
            {
                throw new InvalidOperationException("Hari's Super Administrator permissions cannot be overridden.");
            }
        }

        if (!isAdministrator && allowed.Any(code => !code.EndsWith(".view", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("Individual overrides cannot grant non-administrators edit or management permissions.");
        }

        var allCodes = allowed.Concat(denied).Distinct(StringComparer.Ordinal).ToArray();
        await using (var checkCommand = new NpgsqlCommand("""
            SELECT count(*) FROM clubcrm.permissions
            WHERE code = ANY(@codes) AND is_active;
            """, connection, transaction))
        {
            checkCommand.Parameters.AddWithValue("codes", allCodes);
            var found = (long)(await checkCommand.ExecuteScalarAsync(cancellationToken) ?? 0L);
            if (found != allCodes.Length)
            {
                throw new InvalidOperationException("One or more selected permissions are inactive or unknown.");
            }
        }

        await using (var deleteCommand = new NpgsqlCommand(
            "DELETE FROM clubcrm.user_permissions WHERE user_id = @user_id", connection, transaction))
        {
            deleteCommand.Parameters.AddWithValue("user_id", userId);
            await deleteCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var addCommand = new NpgsqlCommand("""
            INSERT INTO clubcrm.user_permissions (user_id, permission_id, is_allowed, is_active)
            SELECT @user_id, permission.id, permission.code = ANY(@allowed_codes), true
            FROM clubcrm.permissions AS permission
            WHERE permission.code = ANY(@all_codes) AND permission.is_active;
            """, connection, transaction))
        {
            addCommand.Parameters.AddWithValue("user_id", userId);
            addCommand.Parameters.AddWithValue("allowed_codes", allowed);
            addCommand.Parameters.AddWithValue("all_codes", allCodes);
            await addCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await WriteAuditAsync(connection, transaction, actorId, userId, "UPDATE", "user-permissions",
            JsonSerializer.Serialize(new { allowedCodes = allowed, deniedCodes = denied }), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ManagedVenue>> GetVenuesForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT venue.id, venue.name, venue.is_active,
                   COALESCE(user_access.is_allowed, true)
            FROM clubcrm.venues AS venue
            LEFT JOIN clubcrm.user_venue_access AS user_access
              ON user_access.venue_id = venue.id AND user_access.user_id = @user_id AND user_access.is_active
            ORDER BY venue.name;
            """, connection);
        command.Parameters.AddWithValue("user_id", userId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var venues = new List<ManagedVenue>();
        while (await reader.ReadAsync(cancellationToken))
        {
            venues.Add(new ManagedVenue(reader.GetGuid(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3)));
        }

        return venues;
    }

    public async Task<VenueAccessScope> GetVenueScopeAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT user_record.restrict_to_assigned_venues,
                   COALESCE(array_agg(venue.name ORDER BY venue.name)
                       FILTER (WHERE access.is_allowed AND venue.is_active), ARRAY[]::varchar[])
            FROM clubcrm.users AS user_record
            LEFT JOIN clubcrm.user_venue_access AS access
              ON access.user_id = user_record.id AND access.is_active
            LEFT JOIN clubcrm.venues AS venue ON venue.id = access.venue_id
            WHERE user_record.id = @user_id
            GROUP BY user_record.restrict_to_assigned_venues;
            """, connection);
        command.Parameters.AddWithValue("user_id", userId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new VenueAccessScope(reader.GetBoolean(0), reader.GetFieldValue<string[]>(1));
    }

    public async Task SetUserVenueAccessAsync(Guid userId, bool restrictToSelectedVenues,
        IReadOnlyCollection<Guid> allowedVenueIds, Guid actorId, CancellationToken cancellationToken = default)
    {
        var allowed = allowedVenueIds.Distinct().ToArray();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var userCommand = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM clubcrm.users WHERE id = @user_id),
                   EXISTS (SELECT 1 FROM clubcrm.user_roles AS ur
                           JOIN clubcrm.roles AS role ON role.id = ur.role_id AND role.is_active
                           WHERE ur.user_id = @user_id AND role.name = 'Super Administrator');
            """, connection, transaction))
        {
            userCommand.Parameters.AddWithValue("user_id", userId);
            await using var reader = await userCommand.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            if (!reader.GetBoolean(0))
            {
                throw new KeyNotFoundException("The selected user does not exist.");
            }

            if (reader.GetBoolean(1))
            {
                throw new InvalidOperationException("Hari’s Super Administrator access cannot be restricted to venues.");
            }
        }

        await using (var venueCheck = new NpgsqlCommand("""
            SELECT count(*) FROM clubcrm.venues WHERE id = ANY(@ids) AND is_active;
            """, connection, transaction))
        {
            venueCheck.Parameters.AddWithValue("ids", allowed);
            var found = (long)(await venueCheck.ExecuteScalarAsync(cancellationToken) ?? 0L);
            if (found != allowed.Length)
            {
                throw new InvalidOperationException("One or more selected venues are inactive or unknown.");
            }
        }

        await using (var restrictionCommand = new NpgsqlCommand("""
            UPDATE clubcrm.users SET restrict_to_assigned_venues = @restricted WHERE id = @user_id;
            """, connection, transaction))
        {
            restrictionCommand.Parameters.AddWithValue("restricted", restrictToSelectedVenues);
            restrictionCommand.Parameters.AddWithValue("user_id", userId);
            await restrictionCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var deleteCommand = new NpgsqlCommand(
            "DELETE FROM clubcrm.user_venue_access WHERE user_id = @user_id", connection, transaction))
        {
            deleteCommand.Parameters.AddWithValue("user_id", userId);
            await deleteCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        if (restrictToSelectedVenues)
        {
            await using var insertCommand = new NpgsqlCommand("""
                INSERT INTO clubcrm.user_venue_access (user_id, venue_id, is_allowed, is_active)
                SELECT @user_id, venue.id, venue.id = ANY(@allowed_ids), true
                FROM clubcrm.venues AS venue WHERE venue.is_active;
                """, connection, transaction);
            insertCommand.Parameters.AddWithValue("user_id", userId);
            insertCommand.Parameters.AddWithValue("allowed_ids", allowed);
            await insertCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await WriteAuditAsync(connection, transaction, actorId, userId, "UPDATE", "user-venue-access",
            JsonSerializer.Serialize(new { restrictToSelectedVenues, allowedVenueIds = allowed }), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RecordLoginAsync(Guid? userId, string email, bool succeeded, IPAddress? remoteIp, string? userAgent, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.login_history (id, user_id, email, succeeded, remote_ip, user_agent)
            VALUES (@id, @user_id, @email, @succeeded, @remote_ip, @user_agent);
            """, connection);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("user_id", NpgsqlDbType.Uuid, (object?)userId ?? DBNull.Value);
        command.Parameters.AddWithValue("email", UserStore.NormalizeEmail(email));
        command.Parameters.AddWithValue("succeeded", succeeded);
        command.Parameters.AddWithValue("remote_ip", NpgsqlDbType.Inet, (object?)remoteIp ?? DBNull.Value);
        command.Parameters.AddWithValue("user_agent", NpgsqlDbType.Varchar, (object?)userAgent ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<(string Email, bool Succeeded, IPAddress? RemoteIp, DateTimeOffset CreatedAt)>> GetLoginHistoryAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT email, succeeded, remote_ip, created_at
            FROM clubcrm.login_history ORDER BY created_at DESC LIMIT 100;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var history = new List<(string, bool, IPAddress?, DateTimeOffset)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            history.Add((reader.GetString(0), reader.GetBoolean(1), reader.IsDBNull(2) ? null : reader.GetFieldValue<IPAddress>(2), reader.GetFieldValue<DateTimeOffset>(3)));
        }

        return history;
    }

    private static async Task<Guid> GetAssignableRoleIdAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string roleName, CancellationToken cancellationToken, bool allowExistingSuperAdministrator = false)
    {
        if (roleName == "Super Administrator" && !allowExistingSuperAdministrator)
        {
            throw new InvalidOperationException("Super Administrator access is reserved for Hari's protected account.");
        }

        await using var command = new NpgsqlCommand(
            "SELECT id FROM clubcrm.roles WHERE name = @name AND is_active", connection, transaction);
        command.Parameters.AddWithValue("name", roleName);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is Guid id ? id : throw new InvalidOperationException("Select an active role.");
    }

    private static async Task EnsureAnotherSuperAdministratorAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid userId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (
                SELECT 1 FROM clubcrm.users AS user_record
                JOIN clubcrm.user_roles AS ur ON ur.user_id = user_record.id
                JOIN clubcrm.roles AS role ON role.id = ur.role_id AND role.name = 'Super Administrator' AND role.is_active
                WHERE user_record.is_active AND user_record.id <> @id);
            """, connection, transaction);
        command.Parameters.AddWithValue("id", userId);
        if (!(bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false))
        {
            throw new InvalidOperationException("The last active Super Administrator cannot be removed or deactivated.");
        }
    }

    private static async Task WriteAuditAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid actorId, Guid? recordId, string operation, string tableName, string details, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.audit_logs (table_name, record_id, operation, data)
            VALUES (@table_name, @record_id, @operation,
                    jsonb_build_object('actor_id', @actor_id::text, 'details', @details));
            """, connection, transaction);
        command.Parameters.AddWithValue("table_name", tableName);
        command.Parameters.AddWithValue("record_id", NpgsqlDbType.Uuid, (object?)recordId ?? DBNull.Value);
        command.Parameters.AddWithValue("operation", operation);
        command.Parameters.AddWithValue("actor_id", actorId);
        command.Parameters.AddWithValue("details", details);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
