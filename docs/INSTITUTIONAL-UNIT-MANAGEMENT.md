# Institutional unit management — phase 16

Scope: bilingual management of an organization's structural units by its designated local manager. The authenticated API has independent opt-in gates: Organization:UnitManagementEnabled (false by default) and deployment/database/runtime-organization-unit-management.sql after migration 016. The baseline runtime grants script revokes these functions and direct journal access. Never use owner connection credentials in the service.

- Create active root or child; edit bilingual names, normalized ASCII code, class, parent and active state. Codes are unique case-insensitively within the tenant for managed writes; legacy records are preserved.
- Supported classes: administration, department, section, unit, branch, office, committee, division, team.
- Update requires the current revision; conflict is HTTP 409, never silently overwritten. An identical update with the current revision does not append another event.
- Parent must exist in the same tenant. Cycles and active units below inactive ancestors are disallowed. An active descendant or position prevents deactivation. No physical deletion endpoint.
- Dedicated append-only before/after journal with tenant, actor, timestamp and revision. Latest 25 events are visible to the scoped manager only; historical export and full pagination are deferred. Audit and managed mutation share a transaction. Migration-owner maintenance and legacy offline writer are outside this managed audit path; do not use them for ordinary operations.
- The manager's authority is checked live in the database; central accounts and ordinary readers cannot manage even if JWT role claims assert otherwise. Baseline runtime cannot directly update organization_units or see/write the audit journal.
- Job title and position mutation workflows are not enabled. Position dependency checks cover existing active positions. Production hosting, real identity provider, operational backups, independent security review and live data remain outside this synthetic test phase.

Validation: signed restricted-login tests, exhaustive endpoint gate combinations, real identity/browser tests, and independent SQL persistence checks in CI.
