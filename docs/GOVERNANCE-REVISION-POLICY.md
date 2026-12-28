# Phase 22B.1 — governance revision planning policy

This bounded, pure application-layer slice defines how a proposed correction or supersession can be validated before any operational implementation. It does not change the Phase 22A database, expose a route, grant access, approve a meeting, sign a record, cast a vote, or activate new functionality. No real data is needed.

A valid plan identifies the tenant, original lineage root, current predecessor, new distinct record ID, expected predecessor version, next lineage version, kind, meeting, responsible unit, due date, content, external authority reference, reason and trusted actor/time. A plan is an in-memory proposal, not a persisted or legally operative decision. An external reference is a recorded assertion; verifying its authenticity and authority remains a separate human and operational gate.

## Deliberate rules
- The supplied context, predecessor, meeting and unit are expected to be derived by a trusted server under live authorization, not bound from the caller. The pure policy only validates consistency. It cannot independently establish authorization or database truth.
- In a future transactional persistence boundary, the current lineage head and predecessor record version must both match. The lineage version is independent of the predecessor's progress revision. Record ID reuse is rejected locally; global uniqueness, active/current status and concurrent changes must be enforced atomically by persistence.
- Date classification uses the supplied trusted time in UTC. Meeting dates must be historical or current, not before 1900; due date may not precede the referenced meeting. Unit must be active and all records must belong to the target tenant.
- A short explicit code uses the same ASCII alphabet as Phase 22A; normalize case only after validating input. Both kinds require an external authority reference and reason. Original history is not edited.
- Both correction and supersession start the new record at zero progress. The predecessor's progress remains historical even when complete. This conservative first-slice rule prevents silently claiming work was performed under a different revision. Any future progress carry-forward must be separately designed, explicitly authorized and audited.
- Validation results carry a stable failure classification, not raw input. The returned plan contains proposal content, so it must not be logged indiscriminately or returned to unauthorized callers.

## Tests
GovernanceRevisionPolicyTests covers both revision kinds, immutable predecessor, multistep lineage, deterministic evaluation, cross-context records, stale/noncurrent versions, ID reuse, invalid types and content, inactive responsibility, dates and explicit authority references and reason. Tests run with synthetic identifiers and without a database or network.

## Remaining 22B gates
1. Extend the data model and review a transactional persistence strategy (same-tenant references, one current head per lineage, global uniqueness constraints, atomic append-only journal, row locks and optimistic version check, no destructive writes). Prevent any progress update against a superseded predecessor, including through existing Phase 22A routes.
2. Review correction/supersession of meeting and body references separately: no accidental reassignment of downstream records. Define how codes remain unique across historical and current records.
3. Add live manager authorization, opt-in configuration and restrictive function grants, API route allowlist, bilingual UI, and tests for concurrent attempts, revoked managers, missing grants, isolation, secure audit and backup/restore with both original and revised records.
4. Confirm all applicable existing CI and independent operational/security gates before any activation. No production release or real association data under this slice.
