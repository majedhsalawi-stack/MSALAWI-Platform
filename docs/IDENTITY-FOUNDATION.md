# Identity foundation

Initial domain contracts distinguish digital UserAccount from Person and represent organization membership separately. MembershipPolicy denies mismatched, revoked or suspended identities. Issuer/subject must come from validated authentication, not request payloads.

These classes are domain scaffolding in the existing domain project; a separate bounded-context project, persistent identity storage, uniqueness constraints for issuer/subject and membership, authenticated provisioning, OIDC validation, role and resource authorization, and revocation enforcement remain outstanding. No API is enabled. Membership alone does not grant resource permissions.

The institutional migration passed CI with a temporary test-only warning exception; model snapshot parity remains an outstanding release gate.
