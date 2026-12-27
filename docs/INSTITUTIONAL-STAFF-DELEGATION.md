# Institutional staff delegation (migration 013)

The designated manager of an active institution can inspect, grant and revoke the fixed
institutional staff reader role. The feature is restricted to existing, centrally registered,
same-issuer accounts; the manager must obtain the exact opaque account ID from the central
operator via an authorized channel. The central account table exposes the delegation ID for
active non-protected accounts only. There is no central directory or account creation for a manager.

- GET /api/organizations/{tenantId}/staff checks the live manager designation, active membership,
  active organization and identity. It returns only assigned/revoked managed staff in that institution.
- PUT on the same path accepts userId and active only. Organization:StaffWritesEnabled defaults
  to false; the migration owner separately applies runtime-organization-staff.sql for EXECUTE.
  The baseline explicitly revokes EXECUTE and direct audit writes.
- The fixed staff role contains the four existing organizational read permissions. It cannot grant
  platform or manager rights, edit permissions, manage other tenants, or enable a central account.
  Self-management, protected/central users, and the tenant's active manager are excluded.
  No suspended account or inactive pre-existing membership can be activated by delegation.
- A new local membership can be created solely to attach the staff role. Revocation only deactivates
  that role, retains membership and history, and does not disable the global account or independent
  roles (including roles within the same tenant). Global suspension still denies access.
- Tenant advisory/row locks serialize with central tenant lifecycle and manager assignment operations.
  User account rows are locked in stable order and current designation/membership is rechecked.
  The immutable journal is appended atomically; same-state retries do not add duplicate events.
  Direct migration-owner/maintenance writes must be performed under controlled maintenance.
- A reserved role with an unexpected permission set is rejected rather than silently modified.

This is an initial pilot staff role, not full personnel management or arbitrary role design.
Global account suspension, custom roles and sensitive functional permissions remain separate.
The temporary identity-browser lab uses existing synthetic accounts and verifies grant/revoke
and preservation of a pre-existing independent role in another tenant.
