# Institutional executive leadership (phase 21)

A read-only, tenant-scoped executive summary is available in the institutional workspace when the existing **approval workflow pilot** is enabled and its explicit runtime grant is applied after migration 020. It is restricted to an active, eligible organization manager; platform owners, ordinary staff, delegates, and revoked managers cannot obtain the organization-wide summary. The route uses verified identity, server-side tenant/role enforcement, no-store responses, and the restricted PostgreSQL definer function. No names, identifiers, request text, or raw audit payloads are exposed.

## Definitions

- **Readiness now**: active units, eligible members, active positions, positions with an eligible incumbent (including active title/unit ancestry checks), unready positions, active policies, and policies with missing or overlapping effective actors. Delegations are evaluated at the same snapshot. Unready positions may be vacant or have an ineligible incumbent or inactive dependency; this is not exclusively a vacancy count.
- **Queue now**: submitted/reviewed requests and pending stage age at or above the existing 24-hour pilot monitoring threshold. This is informational, not a contractual SLA.
- **Activity**: journal-based submissions, reviews, approvals, returns and rejections for the last 7, 30, or 90 UTC calendar dates including today. A zero-filled daily series matches period totals; submissions and closures are not a single cohort. Today's date is partial.
- **Median closure hours**: median elapsed hours from creation to terminal return/approval/rejection for actual requests closed in the chosen period; the sample count is explicit, with null for no qualifying requests. Returns are terminal in the current workflow. This is not a service-level commitment or causal performance rating.
- **Follow-up signals**: deterministic rules for aged requests, unready policies, and unready positions. These recommend review only; they do not make automated decisions or send external notifications. This is operational intelligence, not a generative AI model.
- **Presentation**: Arabic/English, responsive dashboard, accessible tabular daily detail, clearly labeled current vs period indicators and explicit UTC calendar basis. No saved export or external transmission.

## Scope and validation

The feature is built from existing institutional data and the audit journal, not copied competitor data or interface designs. Tests cover anonymous, ungranted, wrong-tenant, ordinary staff, delegate and revoked access; no raw privileged tables; period validation, daily totals, empty median, live indicators and actual OIDC browser display; the required synthetic restore drill checks the new migration, function grants and revoked-manager denial. New features remain on the draft development branch; production infrastructure, performance targets, encryption, and independent review remain separate gates.
