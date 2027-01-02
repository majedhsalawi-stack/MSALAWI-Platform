# MSALAWI Administrative Correspondence / الاتصالات الإدارية والتعاملات الإلكترونية

**Status:** Phase C1/C1.1, policy and API-independent contracts only. No database writes, screens, template upload, PDF generation, external delivery or real-data pilot are enabled. Review and CI must pass before integration.

## Purpose and ownership

A tenant-owned register of inbound, outbound and internal correspondence with controlled routing, approvals, closure, records and search. Uses the existing organization hierarchy, account membership, permissions and audit infrastructure. Original MSALAWI implementation; no external institution's transactions, artwork, letterhead, credentials or implementation assets are used.

## Actors and lifecycle

- Registry clerk: create draft and register.
- Unit coordinator: route/transfer within the tenant.
- Assigned reviewer: review and return for correction, with a reason.
- Authorized approver: approve in the responsible unit, distinct from the draft creator in C1.
- Closure and archive officers: close approved cases and archive closed cases.
- Template administrators: manage and approve entity identity versions in a future protected endpoint.

Draft → Registered → Assigned → In review → Approved → Closed → Archived. Transfer or return from review reverts to assigned and requires a reason. Closed and archived cases cannot be reopened in C1. Registration number allocation occurs only on a successful register commit; database sequence and retry-idempotency must be enforced later. Centralized registration, delegated/conditional approvals and recall require separate policy review.

## Official A4 stationery / الورق الرسمي A4

- Each tenant can own, publish and version its **own portrait A4 (210 × 297 mm)** official paper, preserving logo, institution name, colors, header, footer, contact details and Arabic/English layout. Only assets owned or authorized by that tenant may be uploaded.
- **Preferred low-friction import:** many associations already have approved stationery as a blank PDF and limited design expertise. The manager can upload their existing PDF directly (no re-creation of the logo, branding, or Word layout), or optionally use a future built-in template designer. The secure import flow presents an A4 preview, an adjustable writing area (simple margin controls and visual confirmation), a draft review, and then authorized publication. New transactions use the approved template as a background behind separately authored document text. Never overlay writing onto a submitted completed correspondence or replace the incoming original.
- **C1.1 PDF intake contract:** accept only an owned/authorized blank stationery file explicitly confirmed by the manager. The initial limit is a single-page portrait A4 PDF up to 10 MiB, with up to 1 mm tolerance for ordinary PDF point rounding and exact A4 normalized output. For multiple pages or non-A4 formats, return guidance rather than silently resize or discard pages. Existing assets remain unchanged; import prepares a draft only, with source and sanitized background fingerprints, suggested adjustable content margins and mandatory layout review before approval.
- Trusted PDF parsing, resource limits, malware inspection and sandboxed conversion to an inert background are implementation gates. Deny encrypted, active, malformed/ambiguous, embedded-file, interactive-form or external-reference PDFs, failed/pending scans, unverified hashes and wrong tenant/upload scope. Preserve original bytes separately with restricted access; do not render the submitted original directly. The reviewed asset bundle must bind the normalized background plus content-area/layout settings as well as versioned identity; the raw PDF hash alone is not approval. User declarations about blank stationery do not substitute for review and sanitization.
- During electronic transaction entry, the institution's approved active template should be available for an official outgoing/internal letter or a registration cover sheet. Metadata-only entry remains valid; no forced template or automatic change to an incoming original. Incoming correspondence is preserved as received; an A4 cover may be created without impersonating the sender.
- C1 enforces explicit template selection, tenant, publication/approval status, A4 dimensions, immutable template ID/version and SHA-256 identity of the approved complete visual asset bundle. The binding is pinned when a draft is prepared. New template versions never rewrite previously recorded stationery.
- C2+ must implement the tenant-scoped, immutable template registry, authorization/asset scanning, actual hash computation and verification, preview/rendering, Arabic RTL and English LTR, legible A4 margins/content pagination, PDF generation and acceptance testing. Never let a client claim dimensions, approval, membership or asset hashes. An official layout is not a digital signature, and a future signature or stamp workflow must separately prove consent, role and authenticity.
- Export and archive should retain exact original and generated PDF when applicable, template ID/version/hash and record metadata; no disclosure across tenants or unauthorized recipients.

## Security, evidence and failure behavior

- Resolve current tenant, user, membership, unit and permissions server-side. A route/body ID is a locator only. No generic platform-admin data access, cross-tenant transfer, direct table grants or implicit permission.
- Standard and confidential records are supported in the pure C1 policy. Confidential records require an additional explicit permission and responsible-unit scope. A live case-level ACL, confidentiality labels for attachments, delegated access and revocation are mandatory production gates; do not expose confidential records via search, reports, logs or AI by default.
- All candidate mutations require optimistic version match; server time cannot precede the current record. Reject missing/inactive units and roles, invalid states, missing transfer reasons, stale snapshots, mismatched template selection and unknown enum values. Database procedures must recheck current membership/ACL/role, version, state, template binding and target membership under transaction locks, verify uniqueness/idempotency and atomically write the record and append-only audit. Policy plans are not credentials.
- Audit includes tenant/case/actor/unit, intended action, old/new state, version and UTC time; document content, subject, original external reference, letterhead assets and restricted correction reasons are not put in generic audit payloads. Persist correction reasons in a protected case-level record only. Rendered documents must never be attached to a general event log.
- No transmission to third parties or AI with real documents until separately authorized data handling and redaction controls are validated.

## Acceptance and delivery slices

1. **C1**: deterministic pure application policy, all directions, valid A4 binding, no cross-tenant or inactive identity, version check, correct workflow, least privilege, no self-approval, metadata-only audit. Automated policy tests with synthetic IDs; no routes or configuration changes. **C1.1:** existing single-page A4 PDF import preparation, mandatory template-manager authorization, trusted inspection, inert background and preview/approval gate.
2. **C2:** migrations and tenant-owned immutable stationery versions, protected database procedures, idempotency, numbering, audit and PostgreSQL integration tests; verify backup/restore.
3. **C3:** fail-closed API routes, original RTL/LTR correspondence workspace with A4 template selection, accessible preview/print, paginated lists and inbox/assignment.
4. **C4:** attachments and secure document rendering/storage, search with case-level ACL, correction/transfer history, reminders, dashboards and export/restore with ownership.
5. **C5:** circulars, configurable approval workflows, authorized e-signature, AI-assisted drafting/OCR with tenant data controls, pilot readiness, negative security and accessibility tests.

No production rollout until the platform's current restore drill and correspondence integration gates are green.
