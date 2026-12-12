# ClubNex Gaming Club CRM

ASP.NET Core MVC application targeting .NET 10, with PostgreSQL persistence and a Vercel Container Services entrypoint.

## Local development

1. Create the database and apply `CrmApp/Database/001_initial_schema.sql`, `CrmApp/Database/002_roles_and_permissions.sql`, and `CrmApp/Database/003_access_control.sql` using a PostgreSQL administrator. The initial schema includes synthetic seed rows. Do not use the application role to install or alter the schema.
2. Set the local database secret outside source control:

   ```powershell
   $env:Database__Password = '<crm_app password>'
   ```

   Development defaults for host, port, database, and role are in `CrmApp/appsettings.Development.json`.
3. Run the application:

   ```powershell
   dotnet run --project CrmApp/CrmApp.csproj
   ```

   `/health/ready` checks PostgreSQL connectivity. The dashboard and CRM routes require sign-in.
4. For a database with no users, set `Security__InitialAdminSetupKey` to a unique secret of at least 32 characters and visit `/Account/Setup` to create the first administrator. The setup page closes once a user exists. Keep this key in a secret provider and remove it after setup.

## Production configuration

Configure these environment variables in the hosting platform; never commit their values:

- `Database__Host`: externally reachable PostgreSQL host (not `localhost`)
- `Database__Port`
- `Database__Name`
- `Database__User`: least-privilege `crm_app`
- `Database__Password`
- `Database__SslMode`: `Require`, `VerifyCA`, or `VerifyFull`
- `Security__InitialAdminSetupKey`: temporary first-admin setup key when needed
- `PORT`: supplied by the container platform

The container definition is `Dockerfile.vercel`; `vercel.json` routes public traffic to that container. Vercel requires its Container Services feature and a PostgreSQL service reachable from Vercel. Local PostgreSQL on a developer PC is not a production database. The image and remote deployment must be tested in an environment with Docker and authenticated Vercel access before release.

## Current application scope

Member create/edit/deactivation, the dashboard, authentication, and access administration use PostgreSQL. Users & Access supports role permissions, user-level permission overrides, module visibility, login history, and venue restrictions. Venue-scoped records and summaries are filtered by assigned venue. Because member, membership, payment, and reward records do not yet carry a venue relationship, those modules are denied to venue-restricted users rather than exposing cross-venue totals.

Most operational modules still provide generic PostgreSQL record management rather than dedicated business workflows. Self-service, QR check-in, payment-gateway integration, invoice/tax handling, member import/migration, backup scheduling and verified restoration, dedicated ticketing, membership renewal, loyalty redemption, gaming-session, campaign, and workforce workflows still require implementation and end-to-end testing. Schema objects alone do not constitute a completed workflow.

A successful local build and PostgreSQL readiness check are not a production deployment. Vercel release, external database connectivity, full role-by-role workflow testing, and production backup/restore verification remain pending until the required hosting, Docker, and authenticated deployment access are available.

## Synthetic gamer dataset

`CrmApp/Database/005_clubnex_synthetic_gamers.sql` creates the `clubnex.gamers` test schema, tier rules, package references and a repeatable 5,000-row fictional gamer import. `clubnex_synthetic_gamers_5000.csv` is a verified export of that test table. Every row has `record_status = 'TEST'`, and names, addresses/cities, `.invalid` test emails and test phone numbers must never be presented as genuine people or imported into production.

Apply migration 005 only to a development/test database. The ASP.NET `/Gamers` screens list, search, filter and mutate these TEST records, while the normal `/Contacts` screens remain for authorized genuine-member workflows.
