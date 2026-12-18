# Audit database protection

A statement-level PostgreSQL trigger rejects UPDATE, DELETE and TRUNCATE on audit_events. Inserts remain allowed. The integration test attempts a direct SQL delete and expects SQLSTATE 55000.

This is defense in depth, not tamper-proof storage. Database owners and privileged administrators can disable or remove triggers. Separate least-privilege runtime and migration roles, backup controls, retention procedures and provenance validation remain required. The migration is SQL-only and does not change the EF model snapshot.
