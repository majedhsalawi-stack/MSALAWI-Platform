# Institutional workforce management — phase 17

Scope: designated local managers can register job titles, an optional organization-specific grade label, and individual positions linked to a tenant's units and job titles. Each position can have at most one current assignee, selected by explicit verified account ID. Multiple positions may be assigned to the same eligible member; this release does not enforce a primary-job rule. Grades are labels, not salary scales or a separate grade catalog. No payroll, personal employment records, performance or staffing contracts are managed.

## Boundary

- Independently disabled by default: Organization:WorkforceManagementEnabled and the explicit execution grants in deployment/database/runtime-organization-workforce.sql after migration 017. Baseline revokes the two functions.
- Manager must have an active local designation, organization, membership and account. Central/protected accounts and ordinary staff cannot manage. Target must be a same-issuer active member with a live reserved manager, staff or specialized institutional role; positions never grant/alter access or reactivate an account.
- One assignment per position. Vacancy requires no assignment. Occupied requires a live eligible member; if eligibility is removed, the assignment remains reserved as review required until expressly released. Replacement requires release first. No physical job title/position deletion API.
- Active positions require active units, ancestors and job titles. Job title cannot be disabled while an active position uses it; position cannot be disabled or structurally moved while assigned. Phase 16's tenant transaction lock serializes managed changes across both workflows. Legacy maintenance with migration-owner credentials remains outside the managed audit contract.
- Required optimistic revision on every update and assignment; stale writes conflict. An identical current-state request has no additional journal row. Audit failure rolls back both occupancy and revision. The journal is append-only; ordinary read directories do not expose assignee identifiers. Runtime has no direct assignment or audit table access.
- Manager view shows the latest 25 events, first 100 eligible candidate suggestions (other eligible member IDs may be entered explicitly). Titles and positions are currently full lists; server pagination, larger-scale performance testing and full audit export are future work.

Synthetic-only validation: signed HTTP tests with a restricted DB role, exhaustive endpoint-gate matrix, real browser/OIDC flow, and independent SQL verification. Production, external identity provider, employment data and infrastructure are not enabled by this phase.
