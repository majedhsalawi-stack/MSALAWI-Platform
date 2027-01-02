# Institutional manager assignment (migration 012)

A central operator with explicit platform.managers.read and platform.managers.manage grants can
view and assign/revoke the one active pilot manager of a tenant. PUT /api/platform/organizations/{id}/manager
is registered only when Platform:ManagerWritesEnabled is explicitly true, and execution of the
restricted database function requires the separate runtime-platform-managers.sql opt-in.
The baseline revokes execution and direct table writes. No grant is implied by organization/user
management. Future offline owner bootstrap grants the two explicit permissions. For an existing
bootstrapped owner, separately verify the protected owner identity and obtain authorized migration-owner
approval to grant the two manager permissions; migration 012 does not silently extend existing grants.

One reserved system role per tenant contains exactly organization.read, organization.units.read,
organization.job_titles.read and organization.positions.read. This is the initial manager designation,
not a full local administrator. Arbitrary role creation, permission management and local delegation
remain disabled. Membership and role assignment are linked using composite tenant keys.
A partial unique index enforces one active designated manager per organization. An active manager
must be revoked explicitly before assigning another. Appointment requires an active organization,
a non-suspended same-issuer account without platform grants/protection, and an absent or active
membership. Existing inactive memberships are not reactivated. Revocation changes only the reserved
role assignment, works during organization suspension, and retains records and unrelated roles.
Repeated same-state requests do not append events. Tenant lifecycle and manager writes serialize
using the tenant advisory lock; the live actor grant and target account are locked during the
function. The audit journal is append-only and written atomically with the membership/assignment.
No direct role mutation, arbitrary permission parameter, hard-coded real owner or public deployment.
The prior account registration gate remains intact. An existing database with a conflicting reserved
role must be reviewed, not silently overwritten.
