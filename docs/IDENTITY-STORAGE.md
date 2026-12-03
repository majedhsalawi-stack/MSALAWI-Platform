# Identity storage baseline

The second migration introduces organizations (Arabic and English names), user accounts keyed by issuer/subject, organization memberships, tenant roles, permission codes and assignments. Composite foreign keys prevent assignments from referencing roles or memberships in a different tenant.

This is a schema-first SQL migration for the previously defined identity domain. No production identity repository, authenticated provisioning, role administration or API access is enabled yet. The SQL tables are not mapped to EF entities; their schema must be tracked and tested separately from the EF model snapshot. The initial migration snapshot gate remains open. Down is destructive and must not be used against live data.

Next: implement a parameterized access store and trusted identity adapter, verify database constraints and revocation against PostgreSQL, then integrate resource authorization and audit.
