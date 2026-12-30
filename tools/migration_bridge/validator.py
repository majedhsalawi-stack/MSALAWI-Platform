"""Bounded, deterministic validation of the 23A synthetic interchange contract.

No network, database, credentials, file writes, or production authorization.
The core receives bytes; callers must acquire only the reviewed synthetic data.
"""
from __future__ import annotations

import csv
import hashlib
import json
import re
import unicodedata
from collections import defaultdict
from dataclasses import dataclass, field
from datetime import date
from typing import Mapping

SCHEMA_VERSION = 1
MAPPING_VERSION = 1
MAX_MANIFEST_BYTES = 16_384
MAX_FILE_BYTES = 131_072
MAX_ROWS = 1_000
MAX_LINE_BYTES = 4_096
MAX_CELL_CHARS = 256
DATASETS = {
    "organization_units": (
        "organization-units.csv",
        ("external_id", "code", "name_ar", "name_en", "parent_external_id", "active"),
    ),
    "projects": (
        "projects.csv",
        ("external_id", "unit_external_id", "code", "name_ar", "name_en", "status", "start_date", "end_date"),
    ),
}
_FIELD = r'(?:[^",\r\n]*|"(?:[^"\r\n]|"")*")'
_CSV_LINE = re.compile(rf"{_FIELD}(?:,{_FIELD})*")
_CONTEXT = re.compile(r"SYN-TENANT-[A-Z0-9]{1,16}")
_BATCH = re.compile(r"SYN-BATCH-[A-Z0-9]{1,24}")
_SHA256 = re.compile(r"[0-9a-f]{64}")


class PackageError(ValueError):
    """A stable, non-sensitive failure code; no untrusted data in the message."""


def _fail(code: str) -> None:
    raise PackageError(code)


def _exact_fields(value: object, expected: set[str]) -> bool:
    return type(value) is dict and set(value) == expected


def _unique_pairs(pairs: list[tuple[str, object]]) -> dict:
    result = {}
    for key, value in pairs:
        if key in result:
            _fail("manifest_duplicate_key")
        result[key] = value
    return result


def _reject_constant(_: str) -> None:
    _fail("manifest_invalid_json")


def _manifest_int(value: str) -> int:
    if len(value) > 10:
        _fail("manifest_invalid_integer")
    return int(value)


def _decode(raw: bytes) -> str:
    try:
        text = raw.decode("utf-8", errors="strict")
    except UnicodeError:
        _fail("invalid_utf8")
    if text.startswith("\ufeff"):
        _fail("utf8_bom_not_supported")
    return text


def _read_manifest(raw: bytes, expected_target: str) -> dict:
    if not isinstance(expected_target, str) or not _CONTEXT.fullmatch(expected_target):
        _fail("synthetic_context_required")
    if type(raw) is not bytes or not 0 < len(raw) <= MAX_MANIFEST_BYTES:
        _fail("manifest_size")
    try:
        manifest = json.loads(_decode(raw), object_pairs_hook=_unique_pairs, parse_constant=_reject_constant, parse_int=_manifest_int)
    except (json.JSONDecodeError, RecursionError):
        _fail("manifest_invalid_json")
    if not _exact_fields(manifest, {"schemaVersion", "mappingVersion", "source", "batchReference", "targetContext", "datasets"}):
        _fail("manifest_fields")
    if type(manifest["schemaVersion"]) is not int or manifest["schemaVersion"] != SCHEMA_VERSION:
        _fail("schema_version")
    if type(manifest["mappingVersion"]) is not int or manifest["mappingVersion"] != MAPPING_VERSION:
        _fail("mapping_version")
    if manifest["source"] != "synthetic-demo":
        _fail("synthetic_source_required")
    if type(manifest["batchReference"]) is not str or not _BATCH.fullmatch(manifest["batchReference"]):
        _fail("batch_reference")
    if type(manifest["targetContext"]) is not str or manifest["targetContext"] != expected_target:
        _fail("target_context_mismatch")
    if type(manifest["datasets"]) is not list or len(manifest["datasets"]) != len(DATASETS):
        _fail("manifest_datasets")
    seen = set()
    for item in manifest["datasets"]:
        if not _exact_fields(item, {"id", "file", "rowCount", "sha256"}):
            _fail("manifest_dataset_fields")
        key = item["id"]
        if type(key) is not str or key not in DATASETS or key in seen:
            _fail("unknown_or_duplicate_dataset")
        seen.add(key)
        if item["file"] != DATASETS[key][0]:
            _fail("unexpected_filename")
        if type(item["rowCount"]) is not int or not 0 <= item["rowCount"] <= MAX_ROWS:
            _fail("row_count_limit")
        if type(item["sha256"]) is not str or not _SHA256.fullmatch(item["sha256"]):
            _fail("invalid_sha256")
    return manifest


def _read_csv(raw: bytes, meta: dict) -> list[list[str]]:
    if type(raw) is not bytes or not 0 < len(raw) <= MAX_FILE_BYTES:
        _fail("file_size")
    if hashlib.sha256(raw).hexdigest() != meta["sha256"]:
        _fail("file_hash_mismatch")
    text = _decode(raw).replace("\r\n", "\n")
    if "\r" in text:
        _fail("invalid_line_ending")
    # Multiline quoted records are deliberately not part of this small contract.
    lines = text.split("\n")
    if lines[-1] == "":
        lines.pop()
    if not lines or len(lines) - 1 > MAX_ROWS or len(lines) - 1 != meta["rowCount"]:
        _fail("row_count_mismatch")
    header = DATASETS[meta["id"]][1]
    records = []
    for index, line in enumerate(lines):
        if len(line.encode("utf-8")) > MAX_LINE_BYTES:
            _fail("line_size")
        if not line or not _CSV_LINE.fullmatch(line):
            _fail("malformed_csv")
        try:
            row = next(csv.reader([line], delimiter=",", quotechar='"', strict=True))
        except csv.Error:
            _fail("malformed_csv")
        if any(len(value) > MAX_CELL_CHARS for value in row):
            _fail("cell_size")
        if index == 0:
            if tuple(row) != header:
                _fail("header_mismatch")
        elif len(row) != len(header):
            _fail("row_width")
        else:
            records.append(row)
    return records


@dataclass(frozen=True)
class Unit:
    external_id: str
    code: str
    name_ar: str
    name_en: str
    parent_external_id: str
    active: bool


@dataclass(frozen=True)
class Project:
    external_id: str
    unit_external_id: str
    code: str
    name_ar: str
    name_en: str
    status: str
    start_date: date
    end_date: date | None


@dataclass
class Row:
    line: int
    key: str | None
    value: Unit | Project | None
    issues: set[str] = field(default_factory=set)


def _external_id(value: str, prefix: str) -> bool:
    return re.fullmatch(rf"SYN-{prefix}-[A-Z0-9]{{1,24}}", value) is not None


def _code(value: str) -> str | None:
    if any(unicodedata.category(char) in {"Cc", "Cf", "Cs"} for char in value):
        return None
    value = value.strip()
    return value.upper() if re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]{0,39}", value) else None


def _name(value: str) -> tuple[str | None, str | None]:
    # Detect control/format characters before trimming so they cannot be hidden.
    if any(unicodedata.category(char) in {"Cc", "Cf", "Cs"} for char in value):
        return None, "invalid_name"
    normalized = unicodedata.normalize("NFC", value.strip())
    if not 1 <= len(normalized) <= 120:
        return None, "invalid_name"
    if normalized[0] in "=+-@":
        return None, "formula_like_name"
    return normalized, None


def _date(value: str) -> date | None:
    if not re.fullmatch(r"[0-9]{4}-[0-9]{2}-[0-9]{2}", value):
        return None
    try:
        parsed = date.fromisoformat(value)
        return parsed if 1900 <= parsed.year <= 2100 else None
    except ValueError:
        return None


def _unit(line: int, fields: list[str]) -> Row:
    key, raw_code, raw_ar, raw_en, parent, active = fields
    issues = set()
    safe_key = key if _external_id(key, "U") else None
    if safe_key is None:
        issues.add("invalid_external_id")
    code = _code(raw_code)
    if code is None:
        issues.add("invalid_code")
    ar, ar_issue = _name(raw_ar)
    en, en_issue = _name(raw_en)
    issues.update(issue for issue in (ar_issue, en_issue) if issue)
    if parent and not _external_id(parent, "U"):
        issues.add("invalid_parent_id")
    if active not in ("true", "false"):
        issues.add("invalid_active")
    value = None if issues else Unit(key, code, ar, en, parent, active == "true")
    return Row(line, safe_key, value, issues)


def _project(line: int, fields: list[str]) -> Row:
    key, unit, raw_code, raw_ar, raw_en, status, start, end = fields
    issues = set()
    safe_key = key if _external_id(key, "P") else None
    if safe_key is None:
        issues.add("invalid_external_id")
    if not _external_id(unit, "U"):
        issues.add("invalid_unit_id")
    code = _code(raw_code)
    if code is None:
        issues.add("invalid_code")
    ar, ar_issue = _name(raw_ar)
    en, en_issue = _name(raw_en)
    issues.update(issue for issue in (ar_issue, en_issue) if issue)
    if status not in ("planned", "active", "completed", "cancelled"):
        issues.add("invalid_status")
    start_date, end_date = _date(start), _date(end) if end else None
    if start_date is None or (end and end_date is None):
        issues.add("invalid_date")
    if start_date is not None and end_date is not None and end_date < start_date:
        issues.add("reversed_dates")
    if status == "completed" and end_date is None:
        issues.add("completed_requires_end_date")
    value = None if issues else Project(key, unit, code, ar, en, status, start_date, end_date)
    return Row(line, safe_key, value, issues)


def _reject(groups: dict[str, list[Row]], candidates: dict[str, Row], key: str, code: str) -> None:
    for row in groups[key]:
        row.issues.add(code)
    candidates.pop(key, None)


def _candidates(rows: list[Row]) -> tuple[dict[str, list[Row]], dict[str, Row]]:
    groups = defaultdict(list)
    for row in rows:
        if row.key is not None:
            groups[row.key].append(row)
    candidates = {}
    for key, group in groups.items():
        if any(row.issues or row.value is None for row in group):
            if len(group) > 1:
                _reject(groups, candidates, key, "conflicting_external_id")
        elif len({row.value for row in group}) != 1:
            _reject(groups, candidates, key, "conflicting_external_id")
        else:
            candidates[key] = group[0]

    code_groups = defaultdict(list)
    for key, row in candidates.items():
        code_groups[row.value.code].append(key)
    for keys in code_groups.values():
        if len(keys) > 1:
            for key in keys:
                _reject(groups, candidates, key, "conflicting_code")
    return groups, candidates


def _prune_parents(groups: dict[str, list[Row]], candidates: dict[str, Row]) -> None:
    while True:
        rejected = [
            key for key, row in candidates.items()
            if row.value.parent_external_id and row.value.parent_external_id not in candidates
        ]
        if not rejected:
            return
        for key in rejected:
            _reject(groups, candidates, key, "unknown_or_rejected_parent")


def _validate_units(groups: dict[str, list[Row]], candidates: dict[str, Row]) -> None:
    _prune_parents(groups, candidates)
    done = set()
    cycles = set()
    for key in candidates:
        path = []
        positions = {}
        current = key
        while current and current not in done:
            if current in positions:
                cycles.update(path[positions[current]:])
                break
            positions[current] = len(path)
            path.append(current)
            current = candidates[current].value.parent_external_id
        done.update(path)
    for key in cycles:
        _reject(groups, candidates, key, "parent_cycle")
    _prune_parents(groups, candidates)


def _validate_projects(groups: dict[str, list[Row]], candidates: dict[str, Row], units: dict[str, Row]) -> None:
    for key, row in list(candidates.items()):
        unit = units.get(row.value.unit_external_id)
        if unit is None:
            _reject(groups, candidates, key, "unknown_or_rejected_unit")
        elif not unit.value.active:
            _reject(groups, candidates, key, "inactive_unit")


def _report_dataset(dataset: str, rows: list[Row], accepted: dict[str, Row]) -> dict:
    counts = {"sourceRows": len(rows), "acceptedForReview": 0, "rejected": 0, "duplicate": 0}
    results = []
    for row in rows:
        result = {"line": row.line, "recordKey": row.key}
        if row.issues:
            counts["rejected"] += 1
            result.update(classification="rejected", issues=sorted(row.issues))
        elif row.key in accepted and accepted[row.key] is row:
            counts["acceptedForReview"] += 1
            result.update(classification="accepted-for-review", issues=[])
        elif row.key in accepted:
            counts["duplicate"] += 1
            result.update(classification="duplicate", issues=["duplicate_identical"], duplicateOf=accepted[row.key].line)
        else:
            raise RuntimeError("unclassified_row")
        results.append(result)
    if counts["sourceRows"] != counts["acceptedForReview"] + counts["rejected"] + counts["duplicate"]:
        raise RuntimeError("reconciliation_failed")
    return {"dataset": dataset, "counts": counts, "rows": results}


def validate_package(manifest_bytes: bytes, files: Mapping[str, bytes], *, expected_target: str) -> dict:
    """Validate and reconcile data in memory. The synthetic target is not authorization."""
    manifest = _read_manifest(manifest_bytes, expected_target)
    if not isinstance(files, Mapping) or set(files) != {value[0] for value in DATASETS.values()}:
        _fail("unexpected_files")
    parsed = {}
    metadata = {item["id"]: item for item in manifest["datasets"]}
    for dataset, (filename, _) in DATASETS.items():
        parsed[dataset] = _read_csv(files[filename], metadata[dataset])

    units = [_unit(line, fields) for line, fields in enumerate(parsed["organization_units"], 2)]
    projects = [_project(line, fields) for line, fields in enumerate(parsed["projects"], 2)]
    unit_groups, valid_units = _candidates(units)
    _validate_units(unit_groups, valid_units)
    project_groups, valid_projects = _candidates(projects)
    _validate_projects(project_groups, valid_projects, valid_units)
    reports = [
        _report_dataset("organization_units", units, valid_units),
        _report_dataset("projects", projects, valid_projects),
    ]
    total = {key: sum(report["counts"][key] for report in reports) for key in reports[0]["counts"]}
    return {
        "mode": "dry-run", "canApply": False, "schemaVersion": SCHEMA_VERSION, "mappingVersion": MAPPING_VERSION,
        "source": "synthetic-demo", "batchReference": manifest["batchReference"], "targetContext": expected_target,
        "manifestSha256": hashlib.sha256(manifest_bytes).hexdigest(),
        "status": "issues-found" if total["rejected"] else "review-required",
        "totals": total, "datasets": reports,
    }
