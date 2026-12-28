# Tenant Data Portability & Backup Center (23C)
Status: accepted product direction and design backlog, not an implemented control or production capability.
Decision date: 2026-12-28.

## Product principle
The organization's continued use should be earned through service quality, not dependence on inaccessible data. Support both authorized migration into MSALAWI and authorized export from it. Provide a distinct tenant-facing Backup and Data Export center that makes coverage and limitations explicit. Preserve existing platform-managed disaster recovery separately.

## Operator experience (proposed)
Place a Backup and Data Export entry within organization settings, visible only to currently authorized tenant administrators/operators. Separate four actions:
- Create a tenant recovery package: select supported datasets, scope, format, destination, retention and approved ownership/key mode; present coverage, omissions, sensitivity and estimated size before confirmation.
- Encrypted download: request a short-lived, authenticated download to a device controlled by the organization; no permanent public URLs. Provide manifest/checksum and key-recovery guidance separately. Never transmit a password or recovery key in the same channel as the encrypted file.
- Organization-owned destination: explicitly provision and validate a destination using a scoped service identity. Support scheduled encrypted delivery only after destination security, connectivity, confidentiality and customer ownership are established. Do not accept arbitrary network addresses or send to unverified endpoints. Start with a single supported destination type behind an opt-in gate, then add reviewed adapters. A browser cannot silently save unattended scheduled copies to an arbitrary local device; local unattended scheduling would require a separately authorized installed agent, not implicit browser access.
- Restore and portability: show history, status, covered dataset versions, verification and expiry; allow test validation/reconciliation in an isolated environment. Provide documented export files for independent use and a clearly separate request for a supported restore. No unsupported claim of seamless restore into every product.

No API credentials, integration keys, signing keys, passwords, password hashes, MFA seeds, session tokens, storage credentials, infrastructure secrets, raw shared PostgreSQL dumps, other tenants' records, or platform-private internals are exported. Record links and document metadata, version history and audit evidence must be tenant scoped and authorized; personal and sensitive fields require purpose, access and retention review. Shared or platform-managed objects may require explicit mapping rather than copying. Explain omissions in the manifest rather than silently dropping them.

## Package contract and portability
Use a versioned, documented neutral interchange schema aligned with Migration Bridge; export supported structured records as machine-readable UTF-8 JSON/CSV where appropriate, and authorized document binaries with manifest references when supported. Avoid spreadsheet formula execution on CSV/Excel-oriented outputs; preserve original values through the canonical interchange representation. Include dataset schema versions, stable external IDs and relations, creation timestamp, row counts, per-file cryptographic hashes, coverage/exclusion report and integrity/authenticity metadata. Generate a consistent snapshot across the supported datasets. Validate paths and sizes; refuse executable files, unsafe archives and traversal on restore. An encrypted package is not a running application or a full machine image.

Use authenticated encryption and reviewed key management, not custom cryptography. Evaluate an organization-controlled recovery key option so exported data can be decrypted with its approved offline tooling independently of an ongoing MSALAWI subscription. Explain key loss and organization recovery responsibilities before confirmation; test the actual workflow. Any platform-managed recovery option must be clearly distinct and not the sole path to portability. Provide documented decryption and schema reading instructions. Avoid key material in package metadata, logs, notifications or source control.

## Authorization and data isolation
- Resolve the tenant from verified identity, current active membership and live export-specific authorization; a request-supplied tenant ID is not proof of authority. Step-up authentication and additional approval for sensitive/full exports and changes to destination/key settings, as determined by the threat model. Require the organization to designate the authorized data custodian, not merely assume all account managers have export rights.
- Implement an explicit export capability scoped to the requesting tenant and permitted datasets. Recheck revocation before packaging and before delivery/download; prevent replay and cross-tenant package or job access.
- Generate through least-privilege tenant-scoped reads. No runtime superuser, direct unrestricted backup access, multi-tenant table dump, production database exposure or access to other organizations. Platform disaster recovery remains a separately controlled infrastructure responsibility and does not replace tenant portability.
- Keep queues and temporary objects encrypted, time-limited and tenant bound; fail closed on timeout, ambiguity or incomplete export. Log actor, tenant, scope, time, destination identifier, status and manifest fingerprint, without secret keys, raw row contents or document payloads.
- Destination adapters require scope-limited credentials, egress allowlists and explicit validation against SSRF and abuse, encrypted transport, safe retry/idempotency and status verification. Customer-managed storage is governed by customer policy; document the handoff and retention responsibilities.

## Offboarding without lock-in
Offer a final authorized portable data export with documented contents and supported schema before closure. Keep final export and service closure separate; neither implies immediate erasure of records subject to an approved retention or contractual/legal hold policy. Confirm delivery and readability with the organization's data custodian, then follow the agreed access-revocation and retention/deletion procedure. Avoid requiring an active product subscription for access to a package already delivered and independently decryptable. Any temporary download availability, fees (if applicable), key custody, retention and export time window must be transparently agreed; no claims about legal compliance or vendor-independent hosting without dedicated review.

## Delivery sequence
- 23C.1 (synthetic): define package manifest, coverage contract, integrity checks and a read-only local sample exporter with open schema. Align with 23A; no real payloads, server connector or authenticated portal integration.
- 23C.2 (synthetic): authenticated opt-in tenant export job and isolated storage, UI preview, key recovery prototype and authorized short-lived encrypted download; tested data isolation and security review first.
- 23C.3 (synthetic): one organization-owned destination adapter with validated scheduling, retry/idempotency, status and history; only supported and reviewed destination configurations.
- 23C.4 (gated pilot): independently reviewed real-data scope and operational responsibilities; full test restore and reconciliation from the tenant package, offboarding exercise and approvals. Self-managed deployment of MSALAWI, if later offered, needs its own deployment/support/licensing decision and operational gates.

## Acceptance and release gates
- [ ] Every supported dataset is accounted for; exact manifest row counts, documented exclusions, stable relations and document hashes reconcile.
- [ ] Tenant A cannot create, inspect, download, restore or receive Tenant B's export by ID manipulation, job replay, role change, destination manipulation or malformed package.
- [ ] Disabled or revoked export authority fails closed, including after enqueue and before delivery; sensitive export approval and step-up paths tested.
- [ ] Encryption, key custody and independent authorized offline decryption/recovery are demonstrated, including wrong key, tampering, expired download and interrupted transfer.
- [ ] No platform secrets, other tenants' data, password material or unsupported fields in package, path, storage metadata or logs.
- [ ] Target restore dry-run rejects malicious files, absent/invalid manifest, unsupported schema, duplicate IDs, missing references and tampering; failed import has no partial business writes.
- [ ] An isolated test restore preserves covered data, links and evidence; report exact differences, including any unsupported data; demonstrate repeatability and rollback.
- [ ] Destination validation, encrypted transport, loss of permissions, interruption, quota, retry and duplicate-delivery behavior tested with no user-controlled arbitrary egress.
- [ ] Data custodian can exercise an independent final export and read it using documented tools after simulated offboarding; account closure is separate from export and retention policy.
- [ ] Arabic/English accessibility and clear warnings; evidence reviewed by security and operational/data-governance owners before real-data activation.

This plan adds no UI, network destination, storage account, identity provider, live export, real personal data, public hosting or fee commitment. No production activation follows from this design approval alone.
