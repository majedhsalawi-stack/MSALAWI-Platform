import csv
import hashlib
import io
import json
from pathlib import Path
import subprocess
import sys
import unittest

from tools.migration_bridge.validator import (
    DATASETS, MAX_FILE_BYTES, MAX_MANIFEST_BYTES, MAX_ROWS, PackageError, validate_package,
)

FIXTURE = Path(__file__).resolve().parents[1] / "fixtures"
TARGET = "SYN-TENANT-A"
ROOT = ["SYN-U-A", "ROOT", "وحدة تجريبية", "Synthetic root", "", "true"]
PROJECT = ["SYN-P-A", "SYN-U-A", "P1", "مشروع تجريبي", "Synthetic project", "active", "2026-01-01", ""]


def csv_bytes(dataset, rows):
    out = io.StringIO(newline="")
    writer = csv.writer(out, lineterminator="\n")
    writer.writerow(DATASETS[dataset][1])
    writer.writerows(rows)
    return out.getvalue().encode("utf-8")


def pack(units=None, projects=None):
    rows = {"organization_units": [ROOT] if units is None else units, "projects": [PROJECT] if projects is None else projects}
    files = {DATASETS[k][0]: csv_bytes(k, v) for k, v in rows.items()}
    manifest = {
        "schemaVersion": 1, "mappingVersion": 1, "source": "synthetic-demo",
        "batchReference": "SYN-BATCH-TEST", "targetContext": TARGET,
        "datasets": [
            {"id": key, "file": DATASETS[key][0], "rowCount": len(rows[key]),
             "sha256": hashlib.sha256(files[DATASETS[key][0]]).hexdigest()}
            for key in DATASETS
        ],
    }
    return manifest, files


def encode(manifest):
    return json.dumps(manifest, ensure_ascii=True).encode("utf-8")


def validate(manifest, files, target=TARGET):
    return validate_package(encode(manifest), files, expected_target=target)


def patch_file(manifest, files, dataset, raw, count=None):
    meta = next(item for item in manifest["datasets"] if item["id"] == dataset)
    files[meta["file"]] = raw
    meta["sha256"] = hashlib.sha256(raw).hexdigest()
    if count is not None:
        meta["rowCount"] = count


def row(report, dataset, index):
    return next(d for d in report["datasets"] if d["dataset"] == dataset)["rows"][index]


class MigrationBridgeTests(unittest.TestCase):
    def assert_package_failure(self, code, manifest, files, target=TARGET):
        with self.assertRaises(PackageError) as failure:
            validate(manifest, files, target)
        self.assertEqual(str(failure.exception), code)

    def assert_raw_failure(self, code, raw, files, target=TARGET):
        with self.assertRaises(PackageError) as failure:
            validate_package(raw, files, expected_target=target)
        self.assertEqual(str(failure.exception), code)

    def test_bundled_fixture_exact_reconciliation(self):
        manifest = (FIXTURE / "manifest.json").read_bytes()
        files = {name: (FIXTURE / name).read_bytes() for name, _ in DATASETS.values()}
        report = validate_package(manifest, files, expected_target=TARGET)
        self.assertEqual(report["totals"], {"sourceRows": 17, "acceptedForReview": 5, "rejected": 10, "duplicate": 2})
        self.assertEqual(report["datasets"][0]["counts"], {"sourceRows": 8, "acceptedForReview": 3, "rejected": 4, "duplicate": 1})
        self.assertEqual(report["datasets"][1]["counts"], {"sourceRows": 9, "acceptedForReview": 2, "rejected": 6, "duplicate": 1})
        self.assertEqual(report["status"], "issues-found")
        self.assertFalse(report["canApply"])

    def test_repeat_is_deterministic(self):
        manifest, files = pack()
        self.assertEqual(encode(validate(manifest, files)), encode(validate(manifest, files)))

    def test_all_valid_requires_review_not_apply(self):
        manifest, files = pack()
        report = validate(manifest, files)
        self.assertEqual(report["status"], "review-required")
        self.assertEqual(report["totals"]["acceptedForReview"], 2)
        self.assertFalse(report["canApply"])

    def test_empty_datasets_are_explicitly_counted(self):
        manifest, files = pack([], [])
        self.assertEqual(validate(manifest, files)["totals"]["sourceRows"], 0)

    def test_unknown_schema(self):
        manifest, files = pack()
        manifest["schemaVersion"] = 2
        self.assert_package_failure("schema_version", manifest, files)

    def test_boolean_schema_is_not_integer(self):
        manifest, files = pack()
        manifest["schemaVersion"] = True
        self.assert_package_failure("schema_version", manifest, files)

    def test_mapping_version(self):
        manifest, files = pack()
        manifest["mappingVersion"] = 2
        self.assert_package_failure("mapping_version", manifest, files)

    def test_non_synthetic_source(self):
        manifest, files = pack()
        manifest["source"] = "other"
        self.assert_package_failure("synthetic_source_required", manifest, files)

    def test_cross_context_fails(self):
        manifest, files = pack()
        self.assert_package_failure("target_context_mismatch", manifest, files, "SYN-TENANT-B")

    def test_real_context_not_accepted(self):
        manifest, files = pack()
        self.assert_package_failure("synthetic_context_required", manifest, files, "real-context")

    def test_invalid_batch_reference(self):
        manifest, files = pack()
        manifest["batchReference"] = "=DEMO"
        self.assert_package_failure("batch_reference", manifest, files)

    def test_unknown_manifest_field(self):
        manifest, files = pack()
        manifest["unexpected"] = "synthetic"
        self.assert_package_failure("manifest_fields", manifest, files)

    def test_duplicate_json_key(self):
        manifest, files = pack()
        raw = encode(manifest).replace(b'"schemaVersion": 1', b'"schemaVersion": 1, "schemaVersion": 1')
        self.assert_raw_failure("manifest_duplicate_key", raw, files)

    def test_duplicate_nested_json_key(self):
        manifest, files = pack()
        raw = encode(manifest).replace(b'"rowCount": 1', b'"rowCount": 1, "rowCount": 1', 1)
        self.assert_raw_failure("manifest_duplicate_key", raw, files)

    def test_malformed_manifest(self):
        _, files = pack()
        self.assert_raw_failure("manifest_invalid_json", b"{", files)

    def test_oversize_manifest(self):
        _, files = pack()
        self.assert_raw_failure("manifest_size", b"x" * (MAX_MANIFEST_BYTES + 1), files)

    def test_huge_json_integer(self):
        manifest, files = pack()
        raw = encode(manifest).replace(b'"schemaVersion": 1', b'"schemaVersion": ' + b"9" * 4500)
        self.assert_raw_failure("manifest_invalid_integer", raw, files)

    def test_nonfinite_json(self):
        manifest, files = pack()
        raw = encode(manifest).replace(b'"schemaVersion": 1', b'"schemaVersion": NaN')
        self.assert_raw_failure("manifest_invalid_json", raw, files)

    def test_unsupported_dataset(self):
        manifest, files = pack()
        manifest["datasets"][0]["id"] = "unknown"
        self.assert_package_failure("unknown_or_duplicate_dataset", manifest, files)

    def test_duplicate_dataset(self):
        manifest, files = pack()
        manifest["datasets"][1] = manifest["datasets"][0].copy()
        self.assert_package_failure("unknown_or_duplicate_dataset", manifest, files)

    def test_unexpected_filename_rejects_traversal(self):
        manifest, files = pack()
        manifest["datasets"][0]["file"] = "../organization-units.csv"
        self.assert_package_failure("unexpected_filename", manifest, files)

    def test_unexpected_file_rejects_archive(self):
        manifest, files = pack()
        files["extra.zip"] = b"synthetic"
        self.assert_package_failure("unexpected_files", manifest, files)

    def test_missing_file(self):
        manifest, files = pack()
        del files["projects.csv"]
        self.assert_package_failure("unexpected_files", manifest, files)

    def test_tampered_file(self):
        manifest, files = pack()
        files["projects.csv"] += b"x"
        self.assert_package_failure("file_hash_mismatch", manifest, files)

    def test_invalid_hash(self):
        manifest, files = pack()
        manifest["datasets"][0]["sha256"] = "not-a-hash"
        self.assert_package_failure("invalid_sha256", manifest, files)

    def test_oversize_file(self):
        manifest, files = pack()
        patch_file(manifest, files, "projects", b"x" * (MAX_FILE_BYTES + 1))
        self.assert_package_failure("file_size", manifest, files)

    def test_manifest_row_limit(self):
        manifest, files = pack()
        manifest["datasets"][0]["rowCount"] = MAX_ROWS + 1
        self.assert_package_failure("row_count_limit", manifest, files)

    def test_row_count_tampering(self):
        manifest, files = pack()
        manifest["datasets"][0]["rowCount"] = 2
        self.assert_package_failure("row_count_mismatch", manifest, files)

    def test_invalid_utf8(self):
        manifest, files = pack()
        patch_file(manifest, files, "projects", b"\xff")
        self.assert_package_failure("invalid_utf8", manifest, files)

    def test_bom_rejected(self):
        manifest, files = pack()
        patch_file(manifest, files, "projects", b"\xef\xbb\xbf" + files["projects.csv"])
        self.assert_package_failure("utf8_bom_not_supported", manifest, files)

    def test_unknown_header(self):
        manifest, files = pack()
        patch_file(manifest, files, "projects", files["projects.csv"].replace(b"status,", b"unexpected,"))
        self.assert_package_failure("header_mismatch", manifest, files)

    def test_ambiguous_delimiter(self):
        manifest, files = pack()
        patch_file(manifest, files, "projects", files["projects.csv"].replace(b",", b";"))
        self.assert_package_failure("header_mismatch", manifest, files)

    def test_malformed_quote(self):
        manifest, files = pack()
        patch_file(manifest, files, "projects", files["projects.csv"].replace(b"Synthetic project", b'Synthetic"project'))
        self.assert_package_failure("malformed_csv", manifest, files)

    def test_wrong_column_count(self):
        manifest, files = pack()
        patch_file(manifest, files, "projects", files["projects.csv"].replace(b"active,", b"active,EXTRA,"))
        self.assert_package_failure("row_width", manifest, files)

    def test_unterminated_quote(self):
        manifest, files = pack()
        patch_file(manifest, files, "projects", files["projects.csv"].replace(b"Synthetic project", b'"Synthetic project'))
        self.assert_package_failure("malformed_csv", manifest, files)

    def test_multiline_quoted_content_rejected(self):
        p = PROJECT.copy()
        p[4] = "Synthetic\nmultiline"
        manifest, files = pack(projects=[p])
        self.assert_package_failure("row_count_mismatch", manifest, files)

    def test_cell_size_bound(self):
        p = PROJECT.copy()
        p[4] = "x" * 257
        manifest, files = pack(projects=[p])
        self.assert_package_failure("cell_size", manifest, files)

    def test_line_size_bound(self):
        p = PROJECT.copy()
        p[4] = "x" * 4097
        manifest, files = pack(projects=[p])
        self.assert_package_failure("line_size", manifest, files)

    def test_crlf_and_quoted_comma(self):
        manifest, files = pack(projects=[[*PROJECT[:4], 'Synthetic, "quoted"', *PROJECT[5:]]])
        patch_file(manifest, files, "projects", files["projects.csv"].replace(b"\n", b"\r\n"))
        self.assertEqual(validate(manifest, files)["totals"]["acceptedForReview"], 2)

    def test_lone_cr_rejected(self):
        manifest, files = pack()
        patch_file(manifest, files, "projects", files["projects.csv"].replace(b"\n", b"\r"))
        self.assert_package_failure("invalid_line_ending", manifest, files)

    def test_identical_duplicates_normalized(self):
        duplicate = ROOT.copy()
        duplicate[1] = "root"
        manifest, files = pack(units=[ROOT, duplicate])
        report = validate(manifest, files)
        self.assertEqual(row(report, "organization_units", 1)["classification"], "duplicate")
        self.assertEqual(row(report, "organization_units", 1)["duplicateOf"], 2)

    def test_conflicting_id_rejects_all_and_dependents(self):
        changed = ROOT.copy()
        changed[3] = "Synthetic different"
        manifest, files = pack(units=[ROOT, changed])
        report = validate(manifest, files)
        self.assertEqual(report["totals"]["rejected"], 3)
        self.assertIn("conflicting_external_id", row(report, "organization_units", 0)["issues"])
        self.assertIn("conflicting_external_id", row(report, "organization_units", 1)["issues"])
        self.assertIn("unknown_or_rejected_unit", row(report, "projects", 0)["issues"])

    def test_invalid_duplicate_poisoned_identity(self):
        changed = ROOT.copy()
        changed[5] = "maybe"
        manifest, files = pack(units=[ROOT, changed])
        report = validate(manifest, files)
        self.assertEqual(report["totals"]["rejected"], 3)
        self.assertIn("conflicting_external_id", row(report, "organization_units", 0)["issues"])

    def test_conflicting_normalized_code(self):
        other = ROOT.copy()
        other[0] = "SYN-U-B"
        other[1] = "root"
        manifest, files = pack(units=[ROOT, other])
        report = validate(manifest, files)
        self.assertEqual(row(report, "organization_units", 0)["issues"], ["conflicting_code"])
        self.assertEqual(row(report, "organization_units", 1)["issues"], ["conflicting_code"])

    def test_orphan_rejected_and_descendant_rejected(self):
        root = ROOT.copy()
        root[4] = "SYN-U-MISSING"
        child = ["SYN-U-B", "CHILD", "فرع تجريبي", "Synthetic child", "SYN-U-A", "true"]
        manifest, files = pack(units=[child, root])
        report = validate(manifest, files)
        self.assertEqual(report["totals"]["rejected"], 3)
        self.assertIn("unknown_or_rejected_parent", row(report, "organization_units", 0)["issues"])

    def test_cycle_self_and_descendant(self):
        root = ROOT.copy()
        root[4] = root[0]
        child = ["SYN-U-B", "CHILD", "فرع تجريبي", "Synthetic child", "SYN-U-A", "true"]
        manifest, files = pack(units=[root, child])
        report = validate(manifest, files)
        self.assertIn("parent_cycle", row(report, "organization_units", 0)["issues"])
        self.assertIn("unknown_or_rejected_parent", row(report, "organization_units", 1)["issues"])

    def test_two_node_cycle_rejects_both(self):
        root = ROOT.copy()
        root[4] = "SYN-U-B"
        child = ["SYN-U-B", "CHILD", "فرع تجريبي", "Synthetic child", "SYN-U-A", "true"]
        manifest, files = pack(units=[root, child])
        report = validate(manifest, files)
        self.assertEqual(row(report, "organization_units", 0)["issues"], ["parent_cycle"])
        self.assertEqual(row(report, "organization_units", 1)["issues"], ["parent_cycle"])

    def test_forward_parent_reference(self):
        child = ["SYN-U-B", "CHILD", "فرع تجريبي", "Synthetic child", "SYN-U-A", "true"]
        manifest, files = pack(units=[child, ROOT])
        self.assertEqual(validate(manifest, files)["totals"]["acceptedForReview"], 3)

    def test_inactive_unit_project_rejected(self):
        root = ROOT.copy()
        root[5] = "false"
        manifest, files = pack(units=[root])
        self.assertEqual(row(validate(manifest, files), "projects", 0)["issues"], ["inactive_unit"])

    def test_invalid_status_and_dates(self):
        p = PROJECT.copy()
        p[5:] = ["unsupported", "2026-02-30", "2026-01-01"]
        manifest, files = pack(projects=[p])
        self.assertEqual(row(validate(manifest, files), "projects", 0)["issues"], ["invalid_date", "invalid_status"])

    def test_completed_requires_end(self):
        p = PROJECT.copy()
        p[5] = "completed"
        manifest, files = pack(projects=[p])
        self.assertEqual(row(validate(manifest, files), "projects", 0)["issues"], ["completed_requires_end_date"])

    def test_reversed_dates(self):
        p = PROJECT.copy()
        p[6:] = ["2026-02-01", "2026-01-01"]
        manifest, files = pack(projects=[p])
        self.assertEqual(row(validate(manifest, files), "projects", 0)["issues"], ["reversed_dates"])

    def test_formula_and_controls_not_reflected(self):
        p = PROJECT.copy()
        p[0] = "DEMO-UNTRUSTED"
        p[1] = "SYN-U-A"
        p[2] = "\tP1"
        p[3] = "  =DEMO-PAYLOAD"
        p[4] = "Synthetic\u202eformat"
        manifest, files = pack(projects=[p])
        report = validate(manifest, files)
        issue = row(report, "projects", 0)
        self.assertIsNone(issue["recordKey"])
        self.assertIn("invalid_code", issue["issues"])
        self.assertIn("formula_like_name", issue["issues"])
        self.assertIn("invalid_name", issue["issues"])
        self.assertNotIn("DEMO-UNTRUSTED", encode(report).decode())
        self.assertNotIn("DEMO-PAYLOAD", encode(report).decode())
        self.assertNotIn("Synthetic root", encode(report).decode())

    def test_manifest_invalid_utf8(self):
        _, files = pack()
        self.assert_raw_failure("invalid_utf8", b"\xff", files)

    def test_rejected_duplicate_group_never_counts_as_duplicate(self):
        orphan = ROOT.copy()
        orphan[4] = "SYN-U-MISSING"
        manifest, files = pack(units=[orphan, orphan])
        report = validate(manifest, files)
        self.assertEqual(report["totals"]["duplicate"], 0)
        self.assertEqual(report["totals"]["rejected"], 3)

    def test_maximum_units_chain_reconciles(self):
        units = []
        for index in range(MAX_ROWS):
            key = f"SYN-U-{index}"
            parent = "" if index == 0 else f"SYN-U-{index - 1}"
            units.append([key, f"U{index}", "وحدة", "Synthetic", parent, "true"])
        manifest, files = pack(units=units, projects=[])
        report = validate(manifest, files)
        self.assertEqual(report["totals"]["sourceRows"], MAX_ROWS)
        self.assertEqual(report["totals"]["acceptedForReview"], MAX_ROWS)

    def test_every_row_classified_exactly_once(self):
        manifest, files = pack(units=[ROOT, ROOT], projects=[PROJECT, PROJECT])
        report = validate(manifest, files)
        for dataset in report["datasets"]:
            counts = dataset["counts"]
            self.assertEqual(counts["sourceRows"], counts["acceptedForReview"] + counts["rejected"] + counts["duplicate"])
            self.assertEqual(len(dataset["rows"]), counts["sourceRows"])
            self.assertEqual(len({row["line"] for row in dataset["rows"]}), counts["sourceRows"])

    def test_cli_only_bundled_fixture(self):
        result = subprocess.run([sys.executable, "-m", "tools.migration_bridge", "--target-context", TARGET], capture_output=True, timeout=10, check=True)
        report = json.loads(result.stdout)
        self.assertEqual(report["totals"]["sourceRows"], 17)
        self.assertFalse(report["canApply"])

    def test_cli_wrong_target_fails_closed(self):
        result = subprocess.run([sys.executable, "-m", "tools.migration_bridge", "--target-context", "SYN-TENANT-B"], capture_output=True, timeout=10)
        self.assertEqual(result.returncode, 2)
        self.assertEqual(json.loads(result.stdout)["error"], "target_context_mismatch")
        self.assertEqual(result.stderr, b"")

    def test_cli_arbitrary_path_not_supported(self):
        result = subprocess.run([sys.executable, "-m", "tools.migration_bridge", "--target-context", TARGET, "--file", "external.csv"], capture_output=True, timeout=10)
        self.assertEqual(result.returncode, 2)
        self.assertEqual(result.stdout, b"")


if __name__ == "__main__":
    unittest.main()
