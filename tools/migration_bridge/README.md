# Migration Bridge — 23A.1 (synthetic dry-run)

**Status:** local candidate for validation only. No import/restore capability, network connection, authentication integration, database grant, UI route or external vendor adapter.

**العربية:** أداة تجريبية معزولة لفحص ملف تبادل محايد قبل أي استيراد. لا تستقبل ملفات الجمعيات الحقيقية ولا تحفظ سجلات في قاعدة البيانات.

## Run the checked-in synthetic fixture

From the repository root, with Python 3.12 (standard library only):

```sh
python -m tools.migration_bridge --target-context SYN-TENANT-A
python -m unittest discover -s tools/migration_bridge/tests -v
```

The CLI does **not** take a package path or archive. It reads only the bundled fixture, returns JSON to standard output and performs no database or network operation. It cannot be used to apply records. The core validator is an in-memory byte interface for reproducible testing, not an authorized service: a matching synthetic target label and SHA-256 do not establish identity, provenance or permission. Do not pass real data to it. The CLI returns 0 for a completed dry-run (even when rows are rejected) and 2 for a package/context rejection; inspect the report, never infer that exit 0 authorizes import.

## Contract v1 / mapping v1

Manifest is strict UTF-8 JSON without BOM, maximum 16 KiB, exact keys:
`schemaVersion`, `mappingVersion` (integer 1), `source` (literal `synthetic-demo`), `batchReference` (`SYN-BATCH-` followed by 1–24 uppercase ASCII alphanumerics), `targetContext` (must equal the caller's independent synthetic context `SYN-TENANT-` + 1–16 uppercase ASCII alphanumerics), `datasets` (exactly the two declared datasets in any order).

Each dataset entry has only `id`, `file`, `rowCount` (integer 0–1000 excluding the header) and lowercase hexadecimal `sha256` of the exact file bytes. Duplicate JSON keys, extra/missing fields/files, unsupported versions, wrong contexts, invalid hashes and unexpected filenames are rejected. Byte hashes detect changes but are not signatures.

| Dataset | File | Exact ordered CSV header |
|---|---|---|
| organization_units | organization-units.csv | external_id,code,name_ar,name_en,parent_external_id,active |
| projects | projects.csv | external_id,unit_external_id,code,name_ar,name_en,status,start_date,end_date |

Strict UTF-8 without BOM; comma delimiter; LF or CRLF line endings; optional final newline; double quotes for quoted cells and doubled quotes for escaping. Multiline records, blank lines, stray quotes, extra/missing cells and trailing ignored columns are not supported. Limits per file: 128 KiB, 1000 data rows, 4096 UTF-8 bytes per physical line, 256 Unicode characters per decoded cell. Structural failure rejects the package, rather than silently skipping rows.

### Mapping and checks
- Unit IDs are `SYN-U-` plus 1–24 uppercase ASCII alphanumerics and project IDs are `SYN-P-` plus 1–24 uppercase ASCII alphanumerics. References are exact and case-sensitive. No real IDs.
- Codes are trimmed, ASCII alphanumerics initially, then ASCII alphanumerics, dot, underscore or hyphen, up to 40 characters; mapped to uppercase. Codes must be unique within each dataset among otherwise valid ID groups.
- Both names are trimmed and NFC-normalized, 1–120 characters. Control and format characters and spreadsheet-formula-leading names are rejected; no names are output in the report. This is not a general personal-data detector or a real-data privacy control.
- Unit parent may be empty (root); otherwise it must identify an accepted unit in the same package. Forward references are supported; cycles, orphan parents and descendants of rejected units are rejected.
- Unit active is exactly `true` or `false`. Projects reference an accepted, active unit in this synthetic mapping; real historic/inactive-unit mappings require a separate contract.
- Project status: `planned`, `active`, `completed`, or `cancelled`. Dates are exact Gregorian YYYY-MM-DD in years 1900–2100. Start is required; end is optional except for completed projects, and cannot precede start.
- Identical normalized rows with equal external ID: first is accepted for review, later rows are duplicates **only if** that group passes relationship checks. Conflicting or malformed repetitions of a valid ID reject the entire group. Colliding normalized codes reject all otherwise valid colliding IDs. References to rejected IDs fail closed.
- Report contents are deterministic for the same input bytes and target. Rows contain physical line number, only a syntactically valid synthetic record key (otherwise null), classification and stable issue codes; no raw cell values. Counts reconcile exactly, both per dataset and overall.

## Expected reproducible demonstration

| Dataset | Source | Accepted for review | Rejected | Duplicate |
|---|---:|---:|---:|---:|
| Units | 8 | 3 | 4 | 1 |
| Projects | 9 | 2 | 6 | 1 |
| Total | 17 | 5 | 10 | 2 |

The fixture intentionally includes a normalized duplicate, conflicting IDs, orphan/cyclic relations, inactive unit reference, reversed dates and formula-like names. Every source row is counted once. No report grants permission to apply.

## Glossary for future bilingual review UI

| Report concept | العربية | English |
|---|---|---|
| accepted-for-review | مقبول للمراجعة | Accepted for review |
| rejected | مرفوض | Rejected |
| duplicate | مكرر | Duplicate |
| issues-found | توجد ملاحظات | Issues found |
| review-required | يتطلب المراجعة | Review required |
| package-rejected | حزمة غير مقبولة | Package rejected |

23B remains disabled: independently authorize acquisition, review exact scoped package/mapping and identity, establish staging encryption and retention, idempotency, audit, reconciliation, rollback and restore before even considering writes. 23C outbound data packages and independent restoration are separate future capabilities. This is not evidence of compatibility with any named external system.
