# Job titles and positions

A job title is a tenant-configured bilingual classification. A position is a distinct organizational seat associated with a unit and a job title. Multiple positions may share a title. A vacant position does not require a person or digital identity.

The initial migration enforces tenant-local codes and composite foreign keys. It deliberately does not implement reporting relationships, appointment history, staffing limits, or automatic access grants. Those require separate domain rules and tests. No runtime grants or API endpoints are enabled for these tables yet.

Acceptance: migration on PostgreSQL; cross-tenant title and unit references rejected; duplicate tenant codes rejected; authorized read/write and audit tests before exposure. Reporting cycles and effective-dated appointments are subsequent gates. Job title alone never grants permissions.
