# Phase 22A — governance decision register

The first governed slice records board/committee references, previously approved meeting records, documented resolutions and implementation progress. It is not a digital signature, voting, quorum validation, formal minutes approval, or a legally operative board decision. Keep external originals and their references. Meeting and body references are immutable after recording; correction/supersession and formal approval workflows remain future scope. No attachments or personal details are required here.

## Authorization and boundaries

- The independent `Organization:GovernanceRegisterEnabled` flag defaults to false. The dedicated runtime grant is opt-in after migration 021. Manager authorization is resolved from verified identity, active tenant, live membership and active eligible manager assignment. No raw table privilege is granted.
- All references, foreign keys and readable pages are tenant-bound; empty or foreign records return no data. Each list has a fixed page size of 25.
- A recorded resolution requires a same-tenant active responsible unit, an external meeting reference and due date at or after that meeting. Implementation progress increases from 0 to 100, requires an explanatory note, is revision-checked, and becomes terminal at completion. This is operational tracking only; completion is not legal cancellation or board approval.
- Changes and their audit events commit together. Immutable bodies, meeting references and audit ledger reject destructive writes. The register journal stores the verified actor ID internally; the resolution history UI surfaces timestamps and before/after progress without actor identifiers.
- The pilot supports Arabic and English and uses UTC dates for overdue classification. No external notification is issued. Real production adoption still requires independent security and operational review.

## Tests

Fail-closed configuration matrix; wrong tenant/role, missing grant and revoked manager denial; optimistic concurrent progress, duplicate references and invalid responsibility/due date; no direct table reads; immutable journal; manager browser creation and implementation tracking; restoration must retain the governance records, audit events, function privileges and revoked-authority denial.
