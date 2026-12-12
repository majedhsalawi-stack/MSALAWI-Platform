# Hierarchy guard

The database rejects changes to unit identity and parent links that create a cycle. The trigger takes a transaction-scoped advisory lock per tenant. Future mutation services must acquire the same lock in a separate statement before reading or changing the hierarchy, use READ COMMITTED, and retry deadlocks as appropriate. The trigger alone is not a verified concurrency guarantee under all isolation levels or multi-row mutations.

Runtime write grants remain disabled. Concurrent mutation tests and a transactional authorization/audit service are required before exposing writes.
