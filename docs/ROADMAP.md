# MSALAWI Product Roadmap

The roadmap is capability-driven and may evolve through ADR/product decisions. Version numbers communicate product maturity, not a promise to implement every aspirational domain immediately.

## v0.1.0-alpha — Baseline
Repository/solution skeleton, .NET API baseline, React shell, health endpoint, initial Person slice, in-memory persistence, tests, Docker Compose and CI baseline.

## v0.2.0 — Institutional Foundation
Enterprise knowledge base, reference architecture, bounded contexts, development standards, PostgreSQL persistence foundation, tenant context/isolation foundation, audit foundation and core organization/identity contracts.

## v0.3.x — Identity, People & Organization
Production-oriented authentication integration, authorization policies, Person/User separation, organizational structures, positions/assignments and tenant administration.

## v0.4.x — Governance Foundation
Governed instruments, meetings, decisions, delegations, authority rules and auditable governance lifecycles.

## v0.5.x — Workflow Foundation
Versioned workflow definitions, instances, work items, approvals, assignment resolution, deadlines/escalations and business-context integration patterns.

## v0.6.x — Documents, Compliance & Reporting Foundations
Document/record controls, compliance/risk primitives and reporting/read-model foundations.

## v0.7–0.9 — Prioritized Business Domains
Introduce selected nonprofit business domains based on validated product priorities (for example membership, volunteering, programs/projects and stakeholder services), consuming the platform engines rather than duplicating them.

## v1.0 — Production Readiness
Security hardening, observability, backup/recovery, performance/scalability validation, operational runbooks, deployment environments, accessibility/bilingual verification, data governance, migration strategy and release/support readiness.

## Roadmap gate
No business domain enters implementation solely because it appears on this roadmap. Product priority, business model, regulatory context, domain model and acceptance criteria are required first.

## Approved delivery priorities — 2026-12-28

Product direction: a distinct, secure operating platform for nonprofit institutions, with practical switching costs reduced through **bidirectional** authorized data portability. A tenant can retain a usable copy of its authorized data and leave without technical lock-in; continued service should be earned through quality. Market capability research informs priorities; advertised competitor capabilities are not verification of working features or security and do not authorize copying interfaces, private data or proprietary materials.

The following sequence refines the capability roadmap without changing the existing version promises:

| Delivery gate | Next scope | Release boundary |
| --- | --- | --- |
| 22B | Correct/supersede recorded governance references and resolutions; preserve history and responsibility | Operational records only; no quorum, electronic signatures, voting or legally operative approval |
| 23A | Migration Bridge: 23A.1 fixture-only validator and deterministic dry-run candidate ([contract](../tools/migration_bridge/README.md)) | No database writes, real personal data, external connections or provider-specific adapters |
| 23B | Explicitly authorized migration staging and reconciliation | Separate approval, threat model, restore/rollback drill and review; no default enabled import |
| 23C | Tenant Data Portability & Backup Center: downloadable tenant packages, authorized scheduled copies, verified restore and exit | Synthetic-only until tenant isolation, encryption/key recovery, destination security, complete reconciliation and restore tests pass; no shared database dumps or credentials |
| 24 | Versioned workflow definitions, assignments and approval routing | Scoped authorization, revocation, concurrency and audit review before activation |
| 25 | Integration hub and reliable notifications | Explicit per-tenant consent/config, protected secrets, test mode and verified delivery |
| 26 | Compliance, risk, and operational monitoring | Configurable evidence and escalation; no claim of regulatory certification |
| 27 | Impact measurement and executive analytics | Transparent definitions and source reconciliation |
| 28 | Assistive institutional AI | Optional, access-scoped, human-reviewed outputs; no autonomous approval or sensitive-data transmission by default |

See [Delivery gates and Migration Bridge design](DELIVERY-GATES-2026-12.md) and [Tenant Data Portability & Backup Center](TENANT-DATA-PORTABILITY.md) for scope, acceptance criteria and release exclusions. Gate numbers are an engineering sequence, not a committed date or production readiness claim.

Production activation remains independently gated: live identity provider and TLS, external security review, authorization/isolation tests, verified backup/restore, operational ownership and approved hosting. All upcoming changes continue on the development branch; test only with synthetic data until those gates and an explicit data-governance decision are satisfied.
