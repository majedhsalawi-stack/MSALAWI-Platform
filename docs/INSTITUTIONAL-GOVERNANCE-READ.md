# Institutional governance and audit read (migration 015)

The designated live manager can view a read-only snapshot of organizational members,
role assignments, effective persisted organizational permissions, and assignment history.
It does not create roles, modify accounts, perform financial operations, or expose a central directory.

GET /api/organizations/{tenantId}/governance is registered only when
Organization:GovernanceReadEnabled is explicitly enabled (default false).
The migration owner must separately grant EXECUTE by applying runtime-organization-governance.sql.
The baseline revokes this execution. The SECURITY DEFINER, STABLE read function rechecks the
verified actor, active organization, active manager membership and assignment on every call.
No direct SELECT or write privilege is granted on the three audit journals. Responses use no-store.

- Member results include only non-central, non-protected accounts of the same issuer in the requested
  tenant, including inactive memberships and revoked assignments. Effective permissions are the
  distinct union of permission rows attached to active assignments when the account, membership
  and institution are active, consistent with PostgresPermissionLookup. Independent feature flags,
  platform grants and business operation prerequisites are not part of this union.
- History combines manager, general staff and specialized profile audit events already retained in
  the database; it does not invent historical entries or include all generic application events.
  It shows before/after assignment state, membership creation, UTC timestamp and actor scope.
  Central actor account IDs are redacted; a local actor ID is shown only for an eligible same-issuer
  non-central account. The subject and IDs of protected/central targets are excluded.
- Optional memberId filters both datasets by exact UUID. A nonexistent or out-of-scope ID yields no
  rows, not a directory lookup. Member and event pages each contain at most 25 rows, with separate
  offsets bounded to 0..10000. Stable ordering and totals refer to one statement snapshot; data may
  change between page requests. Before production, assess volume, indexing and keyset pagination.
- A snapshot timestamp and explicit refresh are shown. This is a read-only point-in-time view,
  not a live notification service or independent security certification.

Testing uses restricted login, real signed bearer tokens, role changes, account/membership suspension,
scope isolation, direct audit SELECT denial, bounded pages and browser refresh after grant/revoke.
No real accounts, data, production hosting or external deployment are used.
