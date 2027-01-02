# Institutional continuity and recovery drill — phase 20

An independent PostgreSQL-only CI preflight verifies the seeded row fingerprints and security manifest without browser dependencies. The full identity-browser CI lab separately takes a **synthetic** PostgreSQL custom-format logical backup after all workflow and access tests, computes and verifies a SHA-256 checksum, restores it into a newly created database in the same disposable cluster, and verifies:

1. The table inventory and deterministic SHA-256 fingerprints of every public table's canonical rows (including migration history and all institutional journals).
2. Normalized schema/table/function ACLs, ownership, RLS configuration, exact function definitions and settings, constraints, indexes, and application triggers. Two specifically identified legacy VARCHAR-array CHECK definitions have an exact, reviewed equivalence mapping for PostgreSQL 17's per-literal text-cast representation on restore; no other constraint variation is ignored. Differences report only object identifiers and hashes.
3. The approved administrative request, distinct actors and seven audit events; destructive journal statements still fail.
4. The restricted login still cannot read raw requests or change protected tables, and a revoked manager does not regain access.

The drill refuses to run outside the hard-coded synthetic environment or overwrite an existing restore target. Backup files are created with restricted local permissions, never uploaded or logged, and removed along with the restored database. The original database is not overwritten. The source is quiescent; data drift or security mismatch fails CI. It logs only elapsed time and number of checked tables.

## Production boundary

A logical lab dump is **not** a production backup system. The archive is not encrypted at rest by this drill; protection is provided by the disposable synthetic lab and private temporary files. Production still requires approved encrypted offsite storage, separate role/secret recovery, retention, point-in-time recovery where required, independent restore verification, real workload RPO/RTO targets and operational approval. No hosting, domain, production credentials, or actual beneficiary data is used. The elapsed synthetic time is diagnostic, not a production service commitment.
