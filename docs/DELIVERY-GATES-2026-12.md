# MSALAWI — approved delivery gates and migration design
Status: accepted product direction; implementation backlog, not a release or security certification.
Decision date: 2026-12-28.

## Baseline
Phase 22A introduced the opt-in governance decision register (board/committee references, previously approved meetings and resolutions, implementation history). The verified branch baseline is commit a79d276e1def5ec3e22a1db8a827b98a59b6c21c; CI run 96 (52243964528) completed successfully. Existing fail-closed defaults, tenant boundaries and audit controls must persist. See INSTITUTIONAL-GOVERNANCE-REGISTER.md, ARCHITECTURE-SECURITY-GATES.md and PILOT-GATEWAY.md. These tests are not external penetration tests or a live production release.

## 22B — governed correction and supersession
Goal: correct erroneous register references and supersede previously recorded resolutions without erasing their history. This is digitization of independently authorized decisions, not their legal approval.
- A correction is a new revision linked to its original record, with reason, external authorizing reference, timestamp, verified actor and tenant. Preserve the original; never overwrite or delete it. Supersession is a distinct state, not approval, cancellation or a substitute for an external governance process.
- Review the domain rules for reference uniqueness, effective/latest record, responsibility and whether progress carries forward before coding. No silent transfer of progress.
- Reuse existing verified tenant and manager authority resolution; any new endpoint and runtime grant must be separately reviewed and fail closed. No direct table privilege for the runtime.
- Review migration/backward-compatibility, reversible operational recovery and audit evidence.
- Acceptance: concurrent attempts cannot create conflicting current revisions; invalid or cross-tenant links, inactive/revoked authority and missing configuration/grants are denied; original and revised records reconcile with audit history; Arabic/English UI makes recorded vs superseded explicit; restoration preserves references, history and access controls.
- Out of scope: votes, quorum, signatures, formal meeting approval, notification, attachment storage and legal/legal-status assertions.

## 23A — Migration Bridge (synthetic dry-run candidate)

**23A.1 implementation:** a standalone standard-library Python 3.12 validator and fixture-only CLI are in [tools/migration_bridge](../tools/migration_bridge/README.md). Local execution verifies 17 synthetic records (5 accepted for review, 10 rejected, 2 duplicate) and 60 passing automated tests. A separately counted CI job is added; full CI and browser review remain required. There is no upload UI, arbitrary external file path, database write, production authorization or vendor-specific compatibility claim.
Goal: reduce onboarding friction by treating portability as a standard capability, not a dependence on one incumbent. A backup is not automatically a transferable or supported interchange format.

### Authorized acquisition
Source acquisition is separate from the import engine. Require the association's documented authorization and a lawful supported export or API; if a vendor supplies a DB backup, first confirm data ownership, scope, format, encryption, permitted access, schema and version. Do not solicit credentials, scrape a protected tenant, alter incumbent records, bypass permissions, or execute arbitrary SQL from an untrusted backup.
No actual exports, competitor schemas, real association data or provider connections are included in 23A. An association-owned copy alone does not prove authority over every record. Validate vendor portability using an authorized sample later; no compatibility claim for any specific vendor today.

### Neutral interchange contract (proposed)
Version 1: a manifest and CSV files with documented UTF-8 headers. A small synthetic fixture provides organization units and non-personal project records only. Use opaque external identifiers. No national IDs, password hashes/tokens, medical or beneficiary records, bank numbers, attachments or real contact information in 23A.
Manifest declares schema version, logical source label, dataset identifiers, row counts, each file's SHA-256 and a batch reference. The ingestion code must reject unknown versions/datasets, unexpected names, malformed records, oversize files/rows/cells and ambiguous delimiters/headers. Do not extract archives or accept executable formats in 23A. Mapping is explicit and versioned; validate relations, duplicates and field rules against a documented target contract; unknown columns or unsupported values are not silently discarded.
A file hash detects byte change, not provenance or export authorization. Reject malformed encoding and spreadsheet formula injection on any report-bound output. Count diagnostics by stable code + synthetic record key; do not emit raw row contents.

### Pipeline and accounting
1. Acquire only the synthetic demonstration fixture.
2. Validate manifest, hash, schema, limits and encoding in an isolated, local process.
3. Bind the submitted dataset to a single authorized target context; dry-run mode cannot persist or send data.
4. Map documented fields; classify each row exactly once as accepted-for-review, rejected, or duplicate. Reject dangling references, conflicting keys and ambiguous mappings.
5. Return a deterministic reconciled report: source totals, per-file totals, each classification and issues. Equal input + mapping + schema version produces the same report; acceptance is not permission to apply.
6. Never create/update target business records in 23A. Do not invoke secrets/configuration for external systems.

### 23A acceptance checklist
- [x] Synthetic fixture and schema candidate checked into the repository; reproducible local run, without network or database credentials.
- [x] Exact expected classification; row totals reconcile per dataset and overall in local tests.
- [x] Tampered file or manifest, invalid schema/encoding/size, duplicate key, orphan relationship, invalid types and unknown fields fail or produce an explicit rejection in local tests.
- [x] Synthetic target mismatch is rejected; target label is not authorization. No target write route, direct database grant or external request is implemented; reports omit raw cells.
- [x] Repeated local validation is deterministic and fixtures contain no real information.
- [ ] CI covers negative paths and cannot report green after zero tests. Existing architecture and recovery suites remain green.
- [ ] Review report accessibility and Arabic/English terminology before exposing a UI.
- [ ] Stage 23B remains disabled until independently approved.

### 23B — future, separately gated import
Before a real pilot: confirm source-specific export permission and actual schema; design isolated encrypted staging and retention/deletion policy; authorize target tenant and scoped importer per run; prohibit cross-tenant batch reuse; define idempotency through unique tenant + source + dataset + external ID, explicit conflict resolution, immutable audit, and transaction/batch rules. Require preview and independent reviewer approval of the exact dataset hash + mapping version. Run reconciliation on supported fields and, when financial data is later supported, independently verify opening balances, currency, totals and ledgers with finance owner. Rehearse backup and rollback before apply; make partial failures visible, never silently drop rows, and verify post-import totals. Retire source only after authorized sign-off. Do not migrate authentication credentials; re-provision identities using the target identity provider. No real data leaves an authorized environment without a distinct documented decision and applicable security/privacy review.

## 23C — Tenant Data Portability & Backup Center (approved direction)
The inbound Migration Bridge is complemented by an outbound tenant-scoped, versioned portability package. Tenant administrators with explicitly assigned export authority may request an encrypted download or configure a verified association-owned destination, with scheduling, manifest/coverage, integrity checks, restore rehearsal and offboarding. No shared-database dumps, identity credentials or cross-tenant content. Restore on a separate instance is an opt-in, independently validated process; a portable data package is not itself a deployable application. See [Tenant Data Portability & Backup Center](TENANT-DATA-PORTABILITY.md) for the staged proposal and acceptance gates. All new UI and real-data operations are disabled until implementation, authorization, data-governance and security review.

## Subsequent product outcomes and acceptance criteria
| Stage | Outcome | Required evidence before enablement |
| --- | --- | --- |
| 24 | Configurable workflow engine | Versioned definitions, permitted transitions, access-scoped assignment, active-role recheck on each transition, concurrency and immutable audit tests; no hardcoded tenant roles. |
| 25 | Integration & notification hub | Mock provider tests, tenant-owned opt-in, least-privilege credentials in protected secret store, no secret logs, rate limits, idempotent retries and delivery status; actual provider onboarding and agreements separate. |
| 26 | Compliance and risk evidence | Versioned requirements, owners, due dates and evidence pointers, auditable exceptions; regulatory interpretation independently reviewed, no guarantee of compliance. |
| 27 | Impact and management analytics | Approved indicator definitions, date/window/units, traceable source totals, tenant-scoped queries and reproducible reports; explicit missing data. |
| 28 | Assistive AI | Opt-in scoped retrieval, no cross-tenant content, protected/redacted inputs, no external transmission by default, audit and mandatory human validation of suggestions; AI cannot sign or approve or make operative decisions. |

## Release discipline
Build each bounded slice behind explicit configuration, retain existing authorization and architecture gates, verify negative paths and restore drills; record the exact source revision and CI outcomes. A plan, demo, green CI, or a vendor's advertisement is not production certification. No paid hosting, domain purchase, live identity provider, external integration account or real-data activation follows from this product direction alone.
