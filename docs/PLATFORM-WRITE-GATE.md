# Platform write gate

POST /api/platform/organizations and PUT /api/platform/organizations/{id} remain opt-in via Platform:OrganizationWritesEnabled (default false), only with authentication enabled. Explicit create/update/status permissions remain mandatory. A separate capability route is registered only with the opt-in; it exposes UI affordances, not authority. The restricted pilot gateway remains read-only by default.

Migration 009 moves central organization mutations behind two narrowly scoped SECURITY DEFINER functions. The functions deny PUBLIC execution, use a fixed trusted search path and fully qualified tables, check the verified issuer/subject against a non-suspended account and an active action-specific grant, lock account/grant rows against concurrent revocation, serialize organization updates, and insert immutable before/after audit data in the same transaction. Historical audit records have nullable name fields. No deletion or permission-management operation is exposed.

Run the baseline runtime-privileges.sql after migrations. It revokes execution of all three functions from the runtime login. Only an explicitly approved write-enabled pilot may subsequently apply runtime-platform-writes.sql, which grants EXECUTE only, not table write or audit privileges. Reapplying the baseline closes execution again. The migration owner must be a dedicated non-superuser owner in any real deployment; the application's verified OIDC identity remains the trusted actor source, and the database does not independently authenticate the end user's JWT.

The synthetic signed HTTP test exercises read-only and opt-in configurations, actual restricted login, direct-write denial, validation, grant changes, account suspension, audit rollback, a revocation race, and serialized concurrent updates. The synthetic identity/browser lab enables only central create/update/status for its fictitious owner and verifies actual UI operations and before/after records. It does not provision a real owner or external paid service. No public release or real data is approved until provider/MFA, deployment, backups, operational security and remaining tenant isolation gates are reviewed.

## Organization lifecycle (migration 010)

Existing and newly created organizations remain active by default for compatibility. A separate opt-in
PUT /api/platform/organizations/{id}/status accepts an explicit boolean `active` and requires the
`platform.organizations.status` grant plus function execution privilege. No role receives that grant
implicitly. The owner directory retains inactive organizations and shows a confirmation before either
transition. No organization, membership or record is deleted; the immutable audit stores the actor,
timestamp and old/new boolean state. Repeating the already committed state is a successful no-op.
The status change locks the grant/account and shares the internal tenant unit writer's transaction
lock. Tenant directory queries and live permission checks reject inactive organizations as soon as
the next request begins after commit, including with pre-existing valid access tokens. In-flight reads
and data already viewed cannot be retroactively revoked. The security session endpoint still checks
identity rather than organization access; tenant membership and permission state remain unchanged.
People and tenant write APIs remain disabled. Revoking the opt-in execution privileges closes the
status function as well. No automatic downgrade that discards lifecycle history is supported:
review and back up the database before migration. This does not provision real accounts or hosting.
