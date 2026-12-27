# Platform account lifecycle and first-owner bootstrap

Migration 011 adds an immutable account audit journal, a protected first-owner marker and three explicit
central grants: platform.users.read, platform.users.create, platform.users.status. None are implied by
organization permissions. No tenant administrator or membership-management route is enabled yet.

## Offline first owner (fresh database only)

The migration owner, on a verified fresh target, may call the SECURITY INVOKER bootstrap function
once with the exact HTTPS OIDC issuer, permanent provider subject, a newly generated internal UUID
and audit UUID. Independently verify the identity against the approved provider (including MFA);
never use a display name, assumed email, password, or a guessed subject. Example for the
disposable identity lab only: see tests/Identity.E2E/Provisioner/Program.cs. There is no HTTP bootstrap
route, default owner, credential, or runtime EXECUTE grant. It refuses any existing central grants
or prior bootstrap audit. Do not clear existing grants to bypass this check; existing databases
require separately reviewed operator recovery/migration. Keep the migration owner credential offline.

## User directory and write boundary

The same verified issuer scopes the directory, registration and status. A dedicated opt-in
Platform:UserWritesEnabled flag (false by default) and runtime-platform-users.sql execution-only
grants are required in addition to the live action-specific permission. Baseline privileges close
all user write functions and the bootstrap function. Register an exact provider subject that an
authorized operator has verified; registration creates a suspended local binding, not an IdP
account, password, membership, role or central grant. Duplicate subjects are rejected, never
rebound. Global enable/disable is explicit and audited; regular operators cannot change themselves,
the first owner or any account with a central grant, including inactive grants. No deletion or
password reset is exposed. Audit failure rolls back a mutation. A valid bearer ticket may still
authenticate at the identity provider and the session diagnostic is identity-only, but suspended
accounts cannot access any enabled tenant or central data route. Requests already completed and
information already viewed cannot be retroactively withdrawn. Tenant assignment, account recovery,
delegation, real provider and deployment remain separate gates. No production downgrade discarding
audit history is supported. No real owner is initialized by this change.

## Browser verification gate

Organization and account browser workflows run independently, against the same disposable database,
in separate browser processes. The organization checks retain all previous assertions; the account
checks require direct read/capability access for the owner, member denial, confirmation in the UI,
initial suspension, true provider login for the registered identity, no implicit membership, and
same-token suspension/reactivation. Each scenario has a hard process deadline and named checkpoints
that omit URLs, tokens and passwords. A timeout is a failure, not a passing test; database audit
verification is required after both scenarios. No test bypasses TLS or authentication.

A diagnosed registration run (CI 77) reached the form submission and recorded exactly one
`platform.user.registered` audit event, but the Playwright response waiter did not settle.
The account scenario therefore submits each mutation exactly once, requires the actual UI success
message and updated row, and independently reads the persisted value with the owner's verified
token. The signed HTTP integration test still requires 201/204 and tests denial, duplicate
registration and rollback. The separate database journal assertions remain mandatory.
