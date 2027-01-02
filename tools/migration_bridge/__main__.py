"""Run only the checked-in synthetic fixture; no arbitrary import path in 23A."""
import argparse
import json
from pathlib import Path

from .validator import DATASETS, MAX_FILE_BYTES, MAX_MANIFEST_BYTES, PackageError, validate_package

FIXTURE = Path(__file__).resolve().parent / "fixtures"


def _bounded(path: Path, limit: int) -> bytes:
    with path.open("rb") as stream:
        return stream.read(limit + 1)


def main() -> int:
    parser = argparse.ArgumentParser(description="Validate the bundled synthetic fixture; never imports records.")
    parser.add_argument("--target-context", required=True, help="Synthetic target context (not authorization)")
    args = parser.parse_args()
    try:
        manifest = _bounded(FIXTURE / "manifest.json", MAX_MANIFEST_BYTES)
        files = {filename: _bounded(FIXTURE / filename, MAX_FILE_BYTES) for filename, _ in DATASETS.values()}
        report = validate_package(manifest, files, expected_target=args.target_context)
    except (PackageError, OSError) as error:
        code = str(error) if isinstance(error, PackageError) else "fixture_unavailable"
        print(json.dumps({"mode": "dry-run", "canApply": False, "status": "package-rejected", "error": code}, sort_keys=True))
        return 2
    print(json.dumps(report, ensure_ascii=True, indent=2, sort_keys=True))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
