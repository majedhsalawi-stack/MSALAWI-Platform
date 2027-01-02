# PostgreSQL permission lookup

A parameterized SQL permission lookup evaluates current account, membership, assignment and exact permission in one database statement. It does not reconstruct domain aggregates or cache grants. This is an alternative persistence read path to the earlier snapshot resolver, not yet wired into the API.

Only a trusted authentication adapter may supply VerifiedIdentity. A requested tenant is not trusted until authorization succeeds. Database errors propagate and must never be treated as authorization success. Resource-specific checks, write-time authorization and revocation race handling, database privileges, and real authentication remain release gates.
