# Application access resolution

AccessResolver checks a verified issuer/subject against a trusted access snapshot, then evaluates active tenant membership and exact permission grants. Missing identities, mismatched accounts, missing snapshots and revoked grants deny access.

The interfaces are contracts only: a real authentication adapter and persistent access store must be implemented before use. The tests use fakes, not actual tokens or database identity records. Resource-level policy, authenticated administration and audited grants remain required. People API remains disabled.
