# Product acceptance gates

This supplement applies to the existing roadmap. Each feature must link to a business requirement and tests. Regulatory requirements must link to reviewed official evidence. Prioritize an end-to-end secure organization management slice before expanding module breadth.

Automated evidence now includes signed-token HTTP integration using synthetic discovery metadata, a restricted PostgreSQL runtime login, persistence rollback and append-only audit checks, and tenant read checks. Remaining gates include real external OIDC and browser login, concurrent hierarchy mutations and permission revocation, least-privilege production write design, row-level security strategy, reproducible frontend dependencies, and deployment acceptance. Internal writer services remain disabled at the API boundary by default until applicable gates pass. See ARCHITECTURE-SECURITY-GATES.md for dependency and endpoint coverage.

Market research and pilot scope do not imply implementation, official partnership, regulatory approval or live integrations.
