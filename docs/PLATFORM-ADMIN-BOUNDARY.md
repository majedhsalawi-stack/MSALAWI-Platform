# Platform administration boundary

Platform grants are separate from tenant role assignments. Initial allowlisted permission is platform.organizations.read only; no wildcard or implicit tenant bypass. No user is automatically granted platform access. No runtime grant, endpoint, provisioning or owner account is enabled yet. Test fixtures use synthetic users. Future platform directory must check verified issuer/subject, active grant and non-suspended account in the same query. Platform write operations require separate permissions, audited provisioning and review.
