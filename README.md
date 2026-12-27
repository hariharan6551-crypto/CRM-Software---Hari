# ClubNex Gaming Club CRM

ASP.NET Core MVC application targeting .NET 10, with PostgreSQL persistence and a Vercel Container Services entrypoint.

## Local development

1. Create the database and apply the required SQL scripts in `CrmApp/Database` using a PostgreSQL administrator. Do not use the application role to install or alter the schema.
2. Set the local database secret outside source control:

   ```powershell
   $env:Database__Password = '<crm_app password>'
   ```

   Development defaults for host, port, database, and role are in `CrmApp/appsettings.Development.json`.
3. Run the application:

   ```powershell
   dotnet run --project CrmApp/CrmApp.csproj
   ```

   On startup, the app opens PostgreSQL and runs `SELECT 1`; it fails to start if the configured database is unreachable or credentials are invalid. `/health/ready` checks connectivity again. CRM pages query PostgreSQL directly on each request, and writes commit to PostgreSQL; saved changes are available to subsequent requests without an intermediate JSON-file sync. A page already open in a browser is not pushed updates automatically and must be refreshed. The dashboard and CRM routes require sign-in.
4. For a database with no users, set `Security__InitialAdminSetupKey` to a unique secret of at least 32 characters and visit `/Account/Setup` to create the first administrator. The setup page closes once a user exists. Keep this key in a secret provider and remove it after setup.

## Production configuration

Configure either a PostgreSQL connection URI (`DATABASE_URL` or `POSTGRES_URL`) or the individual settings below in the hosting platform; never commit their values. A URI must include the externally reachable host, database, `crm_app` username, password, and a TLS query parameter such as `?sslmode=require`.

- `Database__Host`: externally reachable PostgreSQL host (not `localhost`)
- `Database__Port`
- `Database__Name`
- `Database__User`: least-privilege `crm_app`
- `Database__Password`
- `Database__SslMode`: `Require`, `VerifyCA`, or `VerifyFull`
- `Security__InitialAdminSetupKey`: temporary first-admin setup key when needed
- `PORT`: supplied by the container platform

The container definition is `Dockerfile.vercel`; `vercel.json` sets the container service entrypoint and routes public traffic to it. Keep the Vercel project Root Directory at the repository root and deploy a Git commit containing both files. The reported Vercel build used commit `4dce7bd`, which predates these files; the container configuration was added in commit `5e03d90`, so the build was running stale GitHub source rather than the current local configuration. Vercel must build from the updated branch before the entrypoint error can clear. Vercel also needs its Container runtime enabled and a PostgreSQL service reachable from the deployment. Local PostgreSQL on a developer PC is not a production database. Test the remote deployment with authenticated Vercel access and production secrets before release; Vercel performs container builds remotely.

## Current application scope

Member create/edit/deactivation, the dashboard, authentication, and access administration use PostgreSQL. The member form limits the optional verified gaming tier to Bronze, Silver, Gold, Platinum, or VIP, matching the database constraint; unsupported values show a validation message instead of an unhandled database error. Users & Access supports role permissions, user-level permission overrides, module visibility, login history, and venue restrictions. Authorized users with `members.export` can download a LIVE-only member CSV from `/Contacts`; it preserves the current name/email/phone/company search, quotes CSV fields, neutralizes spreadsheet formulas, and audits the actor, row count, and whether a filter was applied. TEST profiles are excluded. Venue-scoped records and summaries are filtered by assigned venue. Because member, membership, payment, and reward records do not yet carry a venue relationship, those modules are denied to venue-restricted users rather than exposing cross-venue totals.

Public business-model research reviewed [Mounties Group](https://www.mountiesgroup.com.au/) and [St George Leagues Club](https://stgeorgeleagues.com.au/). Their public offerings highlight multi-venue membership and community engagement alongside dining outlets, events/promotions, function spaces, and reservations. These are product requirements for future NEXO AI work, not claimed integrations; no reference branding or proprietary design has been copied.

The member Operations screen (`/MemberOperations/Index?id=<member-id>`) records paid-package renewal requests as pending, allows staff to confirm verified receipts, updates membership dates/package, posts idempotent loyalty point adjustments with approver identity, redeems only active non-TEST rewards atomically against the points balance, and writes ticket earn/redeem/expiry entries to the ledger. Reward redemption requires `rewards.manage`; configure only business-approved reward names and point costs. Apply `CrmApp/Database/007_member_operations_permissions.sql` as a database administrator after migrations 001-006. It labels existing `TEST`-named packages with `is_test=true`; member renewal deliberately excludes those packages. Configure actual business-approved packages, fees, ISO 4217 currency codes, and rewards before production use; renewal will not offer packages without currency, and reward redemption displays only active non-TEST rewards. The renewal UI records a payment method but does not charge a card or connect to a payment gateway; confirmation must only occur after staff verifies receipt.

Event management is available at `/Events`: staff can create, schedule, publish, and cancel events; capacity is serialized during issuance; active-member tickets have unique QR tokens; duplicate check-in is prevented; cancellation and verified refund transactions are recorded. Paid event tickets remain blocked until staff manually verifies a receipt. This is not a payment-gateway integration, and the camera scanner depends on browser camera/BarcodeDetector support (a manual QR-link fallback is available). Apply `CrmApp/Database/008_event_ticketing.sql` after migrations 001-007; it is safe to reapply. These event workflows were exercised locally through the authenticated UI against temporary TEST records, which were removed after verification.

Station inventory, bookings, and gaming sessions are available at `/GamingOperations/Stations`, `/GamingOperations/Bookings`, and `/GamingOperations/Sessions`. Admins configure actual stations and their approved hourly rates; rates have no invented defaults. Active members can request bookings; station-row locking prevents overlapping reservations, retries are idempotent, and staff can confirm, reschedule, or cancel with queued member notifications. Sessions can start from a confirmed booking or as a walk-in, move through running/paused/completed states, release the station on completion, and calculate charges from the configured rate (rounded up to a minute). Apply `CrmApp/Database/009_booking_session_workflows.sql` after migration 008; it is safe to reapply. Authenticated UI and PostgreSQL workflows were tested with disposable TEST members/stations, then the fixture records and their audit rows were removed.

Customer Support is available at `/Support/Index`. Staff can create venue-scoped cases, search/filter the queue, assign active staff who have access to that venue, transition cases through validated states, and append internal history notes. All mutations are transactional/audited and venue access is checked in the persistence queries. Apply `CrmApp/Database/010_customer_support.sql` after migration 009; it is additive and safe to reapply. The migration is applied locally, and an authenticated workflow was verified (create, assign, transition to in-progress and resolved, add internal note); all TEST ticket, comment, and audit rows were removed afterward. This module is venue-scoped within the existing single-organization schema; it is not multi-tenant client isolation and does not send customer communications.

Venue Entry & Occupancy is available from the existing Venues navigation at `/VenueAccess/Index`. Authorized receptionists and supervisors can check in currently active members, guests associated with an active host membership, visitors, and temporary-access holders; record exits; and view live occupancy for assigned venues. Administrators can configure approved venue capacity. PostgreSQL row locking serializes admission and capacity changes, capacity limits reject new admissions, duplicate active member entries are prevented by a partial unique index, and entry changes are audited. Apply `CrmApp/Database/011_venue_access_occupancy.sql` after migration 010; it has been applied and safely reapplied against local PostgreSQL 17.11. An authenticated Receptionist workflow was verified through the MVC UI using temporary TEST-only venue/staff/member data; member and guest validation, duplicate prevention, capacity rejection, checkout, role restrictions, and dashboard visitor/occupancy metrics passed. Test records and their audit/login history rows were removed. The dashboard no longer presents the synthetic gamer count as a production KPI. Paid day passes, event-ticket entry verification, QR scanning/issuance, and POS/payment integrations are explicitly not enabled by this workflow.

Payment-gateway integration, invoices/PDF receipts, authorized member CSV import, campaigns/promotions, workforce workflows, F&B/POS and retail/inventory, paid visitor/day passes, function-space and dining reservations, reports, backup/restore, multi-tenant isolation, and SignalR push updates still need implementation and end-to-end testing.

Membership package administration is available at `/MembershipPackages` for administrators. It reads and writes `clubcrm.membership_packages` and `clubcrm.membership_benefit_rules`; TEST packages are read-only, LIVE packages require an explicit price, ISO currency, duration and configured benefits. Packages are inactive by default when created. Member identity validation also checks duplicate email and normalized phone values before save. `CrmApp/Database/016_live_phone_uniqueness.sql` adds a database-enforced unique index for normalized LIVE-member phone numbers; TEST profiles are excluded from that LIVE phone constraint. Existing global email uniqueness is retained. Apply migration 016 after 015; it is additive and safe to reapply when no duplicate LIVE phone numbers exist.
A successful local build and PostgreSQL readiness check are not a production deployment. Vercel release, external database connectivity, full role-by-role workflow testing, and production backup/restore verification remain pending until the required hosting, database, and authenticated deployment access are available.

## Global synthetic member profiles

`CrmApp/Database/012_synthetic_member_isolation.sql` adds `clubcrm.members.record_status` (`LIVE`/`TEST`), approved-tier and birthday/card-date constraints, partial indexes, and a database trigger that prevents `crm_app` from creating, editing, or deleting TEST member rows. Existing members are classified `LIVE`. Application member lists, eligibility checks, and operational dashboard counts exclude TEST members. `CrmApp/Database/generate_synthetic_global_members.py` maps the existing registration fields directly onto `clubcrm.members`: generated UUID to `id`, CRM number to `member_number`, profile/contact/address fields, ISO country code, birthday, gamer pass/card date, gaming tier, communication/access preferences and notes. Generated rows are `TEST` and `Inactive`; they create no membership, payment, loyalty, or ticket records.

The reproducible generator uses seed `20261212` and reference date `2026-12-12`; it uses PostgreSQL `COPY`, validates the full batch in a transaction, and refuses duplicate keys or a second `SYN-GLB` batch. To run it against a development database, configure the `crm_master` secret without committing it, then run `python .\\CrmApp\\Database\\generate_synthetic_global_members.py --seed 20261212`. Use `--migration-only` to apply the isolation schema without importing rows. Re-running the full import intentionally fails rather than overwriting existing data.

The local import completed on 2026-12-12: exactly 5,000 TEST profiles across 30 ISO country codes (166-167 per country), alongside 3 pre-existing LIVE members. The 2 existing membership rows were unchanged. All 5,000 IDs, member numbers, names, emails, phones and gamer cards are unique; no required fields or date checks failed. Tier counts: Bronze 966, Silver 1,063, Gold 1,009, Platinum 967, VIP 995. Every contact/door preference is false; test emails use the reserved `.invalid` domain, and generated phone values are synthetic/non-routable. UAE postal codes are `NULL` because the UAE has no standardized postal-code system; all other generated countries have geographically matched postal codes. Do not contact, issue access, or use these profiles as genuine members. The `/Contacts` workflow and operational dashboard continue to show LIVE records only.

## Synthetic gamer dataset

`CrmApp/Database/005_clubnex_synthetic_gamers.sql` creates the `clubnex.gamers` test schema, tier rules, package references and a repeatable 5,000-row fictional gamer import. `clubnex_synthetic_gamers_5000.csv` is a verified export of that test table. Every row has `record_status = 'TEST'`, and names, addresses/cities, `.invalid` test emails and test phone numbers must never be presented as genuine people or imported into production. These synthetic gamer records are separate from `clubcrm.members`; the production dashboard no longer counts or displays the TEST gamer total.

Apply migration 005 only to a development/test database. The ASP.NET `/Gamers` screens list, search, filter and mutate these TEST records, while the normal `/Contacts` screens remain for authorized genuine-member workflows.


## CLUBNEX enterprise implementation update

- Migration `013_enterprise_business_logic.sql` adds membership benefit rules, venue/package access rules, persistent NEXO AI conversations, message history and explicit action approvals.
- The migration adds 36 business functions and 53 stored procedures (including an explicit cursor-based expiry routine), audit triggers and operational indexes. Existing routines remain in place.
- The routines cover member registration and duplicate checks, paid join/renewal, ticket entitlements and redemption, loyalty/rewards, venue capacity and daily entry limits, station availability and booking limits, session lifecycle, event ticket check-in, draw-entry ticket consumption, support workflows, campaign opt-in, notifications, expiry reconciliation, access permissions and NEXO approval records.
- Migration `014_synthetic_test_members_import.sql` loads the existing 5,000 synthetic source records into `clubcrm.members` with `record_status='TEST'`, preserving the original source attributes in `clubcrm.synthetic_member_source_data`. It is idempotent and does not delete or overwrite LIVE member records.
- NEXO AI uses the branch-scoped Neon AI Gateway credentials, persists multi-turn conversation history, and receives only permission-checked CRM summaries. It does not execute consequential actions; approvals are stored separately for secure application workflows.
- The app container now uses the Debian .NET 10 image family. The Vercel runtime log identified a separate production database authentication failure for the `crm_app` role; its password was rotated and the encrypted production connection setting was updated.

**Validation note:** SQL migration execution and positive/negative workflow tests were run against a disposable Neon validation branch before applying the additive migrations to the production branch. Production row counts and permissions must be rechecked after each deployment.
