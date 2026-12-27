# Institutional role permission matrix (migration 014)

The role permission matrix introduces two fixed read-only profiles for a live, designated local manager.
The existing general staff-reader role remains separate and is unchanged.

| Profile key | Scope |
|---|---|
| structure | organization.read, organization.units.read |
| workforce | organization.read, organization.job_titles.read, organization.positions.read |

GET /api/organizations/{tenantId}/role-profiles returns the intended catalog and the current
specialized profile assignments for that tenant only, including revoked assignments. It is not an
effective-permissions report for every existing role. PUT requires authentication, an explicit
Organization:ProfileWritesEnabled flag (default false), and separate migration-owner approval to apply
runtime-organization-profiles.sql. The baseline revokes execution and direct writes to the audit journal.
The request selects a catalog key, not arbitrary permission strings or role IDs.

Each assignment may add an active local membership to a centrally registered same-issuer account.
The target cannot be the acting manager, protected account, central operator, or active manager in that tenant.
A suspended account or independently disabled membership cannot be activated. Revocation affects only
the selected profile, not the account, membership, other assignments or other tenants. Effective read
permissions are additive across active roles; granting both profiles intentionally combines them.
No existing accounts or roles are silently upgraded, and no financial, executive or custom roles are created.

The function shares the tenant lifecycle/advisory lock, locks accounts in stable order, rechecks the
live manager designation and verifies the exact reserved profile's permissions before granting.
An immutable, atomic audit journal records profile, actor, target, tenant, previous/new active state,
and membership creation; retries in the same state do not add duplicate events. Audit entries
are retained in the database; a general audit history/reporting interface is a separate future task.

The temporary browser lab verifies the real bilingual matrix, grant/revoke using a central account ID,
specific successful and forbidden resource requests with the same bearer ticket, and preservation of
prior independent access. This pilot is not a production deployment.
