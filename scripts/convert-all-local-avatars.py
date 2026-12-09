#!/usr/bin/env python3
"""Build once, convert every registered local avatar, and collect inspected packages."""
import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor, as_completed
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import shutil
import subprocess
import sys
import uuid

import avatar_registry
from avatar_registry import sha256
import vrm_reference

check_package = runpy.run_path(str(Path(__file__).with_name("check-converted-batch.py")))["check_case"]


def write_json(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def compare_unity(case, input_path, directory, build, repo, timeout):
    """Replay the registered capture, never an earlier parity result or a learned baseline."""
    if input_path.suffix.lower() == ".vrm":
        try:
            reference = vrm_reference.prepare(case, repo / ".local", sha256(input_path))
            if reference.get("status") == "not-captured":
                return reference, None
            snapshot = directory / "vrm-parser.json"
            with (directory / "vrm-parser.log").open("xb") as log:
                subprocess.run(["dotnet", str(build / "UnityReferenceDump.dll"), "--vrm-bones",
                                str(input_path), str(snapshot)], stdout=log, stderr=subprocess.STDOUT,
                               timeout=timeout, check=True)
            return dict(reference, status="awaiting-package", parserPath=str(snapshot), parserSha256=sha256(snapshot)), None
        except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError) as error:
            return {"status": "failed", "error": str(error)}, None
    capture = case.get("unityResolvedCollection", {})
    coverage_name = capture.get("coveragePath") or case.get("prefabUnityCheck", {}).get("coveragePath")
    if not coverage_name:
        return {"status": "not-captured", "reason": "No Unity coverage registered; capture Unity reference first"}, None
    provenance = {}
    try:
        coverage_path = Path(coverage_name).resolve()
        manifest = avatar_registry.Capture.read(coverage_path)
        coverage = manifest.data
        provenance = {"sourceCoveragePath": str(coverage_path), "sourceCoverageSha256": manifest.digest}
        if (coverage.get("format") != "resopon.unity-resolved-coverage"
                or coverage.get("schemaVersion") != 1):
            raise ValueError("Invalid Unity coverage manifest")
        matches = [c for c in coverage["cases"] if c["id"] == case["id"]]
        if len(matches) != 1:
            raise ValueError("Unity coverage must contain exactly one matching case ID")
        reference = dict(matches[0])
        if Path(reference["inputPath"]).resolve() != input_path:
            raise ValueError("Unity capture input differs from registered conversion input")
        if reference["status"] != "captured":
            return dict(provenance, status="not-captured", captureStatus=reference["status"],
                        reason=reference.get("reason", reference.get("error", "Unity reference not captured"))), None
        # Verify the production parser selects this same prefab, including default selection.
        reference["conversionArguments"] = case.get("arguments", [])
        baseline = directory / "unity-baseline"
        baseline.mkdir()
        manifest = baseline / "coverage.json"
        write_json(manifest, {"format": "resopon.unity-resolved-coverage", "schemaVersion": 1,
                              "cases": [reference]})
        output = directory / "unity-comparison"
        command = [sys.executable, "-B", str(repo / "scripts/test-unity-resolved.py"), str(manifest),
                   "--reference-dump", str(build / "UnityReferenceDump.dll"),
                   "--output", str(output), "--work", str(directory / "unity-work"),
                   "--timeout", str(timeout)]
        with (directory / "unity-comparison.log").open("wb") as log:
            run = subprocess.run(command, cwd=repo, stdout=log, stderr=subprocess.STDOUT, timeout=timeout + 120)
        report_path = output / "report.json"
        replay = json.loads(report_path.read_text(encoding="utf-8"))
        result, = replay["cases"]
        if result["id"] != case["id"] or replay["converterSha256"] != sha256(build / "ResoPon.dll"):
            raise ValueError("Unity replay case/converter identity mismatch")
        if run.returncode != 0 and result["status"] == "matched":
            raise ValueError("Unity replay failed despite a matched case")
        verified = reference if result["status"] in ("matched", "different", "incomplete") else None
        return dict(result, **provenance, reportPath=str(report_path), exitCode=run.returncode), verified
    except (OSError, ValueError, KeyError, TypeError, subprocess.TimeoutExpired) as error:
        return dict(provenance, status="failed", error=str(error)), None


def validation_status(conversion, comparison):
    unity = comparison["status"]
    if conversion == "failed" or unity in ("different", "failed", "producer-failed", "missing-dependency", "selection-mismatch"):
        return "failed"
    if comparison.get("dependencyScope") or comparison.get("blinkComparison", {}).get("status") != "matched":
        return "incomplete"
    return "passed" if unity == "matched" else "incomplete"


def compare_saved_blink(unity, bindings):
    comparison = unity.get("blinkComparison", {})
    if (unity.get("dependencyScope") or comparison.get("status") != "matched"
            or comparison.get("expected") is None or comparison.get("actual") is None):
        return None
    source = comparison["expected"]["bindings"]
    if unity.get("projection") == "vrm-humanoid":
        separate = {"Left", "Right"} <= {binding["side"] for binding in source}
        selected = {"Left", "Right"} if separate else {"Combined"}
        source = [binding for binding in source if binding["side"] in selected]

    expected = Counter((b["side"], b["shape"], b["index"]) for b in source)
    actual = Counter((b["Side"], b["Shape"], b["ShapeIndex"]) for b in bindings)
    differences = [dict(kind=kind, side=side, shape=shape, index=index, count=count)
                   for kind, targets in (("missing", expected - actual), ("unexpected", actual - expected))
                   for (side, shape, index), count in sorted(targets.items())]
    return dict(status="different" if differences else "matched", differences=differences)


def inspect_blink(item, directory, smoke, timeout):
    if item["status"] != "passed":
        return {"status": "unverified", "reason": "Conversion or inspection failed"}
    try:
        directory.mkdir()
        with (directory / "smoke.log").open("xb") as log:
            subprocess.run([str(smoke), "--blink", str(directory), item["outputPackage"]],
                           stdout=log, stderr=subprocess.STDOUT, timeout=timeout, check=True)
        report = json.loads((directory / "blink.json").read_bytes())
        if report["packageSha256"] != item["packageSha256"]:
            raise ValueError("Blink report and inspected package checksums differ")
        bindings = report["bindings"]
        if not isinstance(bindings, list) or report["status"] != ("verified" if bindings else "absent"):
            raise ValueError("Blink result does not describe the inspected bindings")
        comparison = compare_saved_blink(item["unityComparison"], bindings)
        if comparison is not None:
            report["sourceComparison"] = comparison
        return report
    except (OSError, ValueError, TypeError, KeyError, subprocess.SubprocessError) as error:
        return {"status": "unverified", "reason": str(error), "log": str(directory / "smoke.log")}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--jobs", type=int, default=2)
    parser.add_argument("--timeout", type=int, default=1800, help="Seconds per conversion/inspection")
    parser.add_argument("--blink-smoke", type=Path, help="ExpressionSmoke executable for saved blink motion checks")
    args = parser.parse_args()
    if args.jobs < 1 or args.timeout < 1:
        parser.error("Jobs and timeout must be positive")
    if args.blink_smoke:
        args.blink_smoke = args.blink_smoke.resolve()
        if not args.blink_smoke.is_file():
            parser.error("ExpressionSmoke executable not found")
    repo = Path(__file__).resolve().parents[1]
    registry_path = repo / ".local/avatar-tests.json"
    registry_bytes = registry_path.read_bytes()
    registry = json.loads(registry_bytes.decode("utf-8-sig"))
    cases = registry["cases"]
    ids = [case["id"] for case in cases]
    if (registry.get("version") != 1 or not ids or len(set(ids)) != len(ids)
            or any(not re.fullmatch(r"[a-z0-9][a-z0-9_-]*", value) for value in ids)):
        parser.error("Invalid registry version or case IDs")
    for case in cases:
        extra = case.get("arguments", [])
        if not isinstance(extra, list) or any(not isinstance(value, str) for value in extra):
            parser.error(f"Invalid arguments: {case['id']}")
    run_id = datetime.now().strftime("%Y%m%d-%H%M%S") + "-" + uuid.uuid4().hex[:8]
    root = repo / ".tmp_verify/all-avatar-conversions" / run_id
    packages = root / "packages"
    packages.mkdir(parents=True)
    (root / "registry.json").write_bytes(registry_bytes)
    environment = dict(os.environ, RESOPON_NOPAUSE="1")
    report = {
        "startedUtc": datetime.now(timezone.utc).isoformat(),
        "gitHead": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=repo, text=True).strip(),
        "hasUncommittedChanges": bool(subprocess.check_output(
            ["git", "status", "--porcelain"], cwd=repo, text=True).strip()),
        "registrySha256": hashlib.sha256(registry_bytes).hexdigest(),
        "packageDirectory": str(packages), "status": "running", "cases": [],
        "clientValidation": "not-performed",
    }
    write_json(root / "report.json", report)
    print(f"Output: {root}", flush=True)
    build = root / "build"
    with (root / "build.log").open("wb") as log:
        result = subprocess.run(["dotnet", "build", "tests/UnityReferenceDump", "-c", "Release",
                                 "-o", str(build)], cwd=repo, env=environment,
                                stdout=log, stderr=subprocess.STDOUT)
        if not result.returncode and any(c.get("unityVrmCollection", {}).get("status") == "captured" for c in cases):
            result = subprocess.run(["dotnet", "build", "tests/PackageRegressionDump", "-c", "Release",
                                     "-o", str(root / "package-dump")], cwd=repo, env=environment,
                                    stdout=log, stderr=subprocess.STDOUT)
    if result.returncode:
        report.update(status="build-failed", buildExitCode=result.returncode)
        write_json(root / "report.json", report)
        return 1
    report["converterSha256"] = sha256(build / "ResoPon.dll")
    report["referenceDumpSha256"] = sha256(build / "UnityReferenceDump.dll")

    def convert(case):
        case_id = case["id"]
        directory = root / "cases" / case_id
        directory.mkdir(parents=True)
        item = {"caseId": case_id, "inputPath": case["inputPath"], "status": "running",
                "commands": [], "startedUtc": datetime.now(timezone.utc).isoformat(),
                "unityComparison": {"status": "not-run", "reason": "Input preparation did not complete"}}

        def invoke(arguments, log_name):
            command = ["dotnet", str(directory / "build/ResoPon.dll"), *arguments]
            record = {"arguments": command, "log": str(directory / log_name), "exitCode": None}
            item["commands"].append(record)
            with (directory / log_name).open("wb") as log:
                process = subprocess.run(command, cwd=directory, env=env,
                                         stdout=log, stderr=subprocess.STDOUT, timeout=args.timeout)
            record["exitCode"] = process.returncode
            if process.returncode:
                raise RuntimeError(f"{log_name} exited {process.returncode}")

        print(f"Starting {case_id}", flush=True)
        try:
            input_path = avatar_registry.input_path(registry_path, case)
            item["inputPath"] = str(input_path)
            item["inputSha256"] = sha256(input_path)
            item["unityComparison"], reference = compare_unity(case, input_path, directory, build, repo, args.timeout)
            print(f"Unity {case_id}: {item['unityComparison']['status']}", flush=True)
            shutil.copytree(build, directory / "build")
            temp = directory / "temp"
            temp.mkdir()
            env = dict(environment, TEMP=str(temp), TMP=str(temp))
            invoke([str(input_path), *case.get("arguments", []), "--output", str(directory / "output")],
                   "convert.log")
            outputs = list((directory / "output").glob("*.resonitepackage"))
            if len(outputs) != 1:
                raise RuntimeError(f"Expected one package, found {len(outputs)}")
            source_hash = sha256(outputs[0])
            invoke(["--inspect", str(outputs[0])], "inspect.log")
            if sha256(input_path) != item["inputSha256"]:
                raise ValueError("Conversion input changed during validation: " + str(input_path))
            if reference is not None:
                if reference["inputSha256"] != item["inputSha256"]:
                    raise ValueError("Unity comparison and conversion used different input checksums")
                avatar_registry.verify_project_files(reference)
            target = packages / f"{case_id}__{outputs[0].name}"
            staged = temp / "package.partial"
            try:
                shutil.copy2(outputs[0], staged)
                if sha256(staged) != source_hash:
                    raise RuntimeError("Collected package hash differs from inspected output")
                staged.rename(target)
            finally:
                staged.unlink(missing_ok=True)
            item.update(status="passed", outputPackage=str(target), packageSha256=source_hash,
                        packageBytes=target.stat().st_size)
            unity = item["unityComparison"]
            if unity["status"] == "awaiting-package":
                result = check_package(item, directory / "vrm-comparison", root / "package-dump/PackageRegressionDump.dll",
                                       args.timeout)
                unity.update(status="matched" if result["status"] == "matched-covered-fields" else result["status"],
                             **{k: result[k] for k in ("comparisonPath", "parserStatus", "blinkComparison", "summary", "error", "reason")
                                if k in result})
        except Exception as error:
            item.update(status="failed", error=str(error))
        item["validationStatus"] = validation_status(item["status"], item["unityComparison"])
        if args.blink_smoke:
            item["blink"] = inspect_blink(item, directory / "blink", args.blink_smoke, args.timeout)
            if (item["blink"]["status"] == "unverified"
                    or item["blink"].get("sourceComparison", {}).get("status") == "different"):
                item["validationStatus"] = "failed"
        item["finishedUtc"] = datetime.now(timezone.utc).isoformat()
        write_json(directory / "result.json", item)
        print(f"{item['status']}: {case_id}", flush=True)
        return item

    with ThreadPoolExecutor(max_workers=args.jobs) as executor:
        futures = [executor.submit(convert, case) for case in cases]
        for future in as_completed(futures):
            report["cases"].append(future.result())
            report["cases"].sort(key=lambda item: ids.index(item["caseId"]))
            write_json(root / "report.json", report)
    report["passed"] = sum(item["status"] == "passed" for item in report["cases"])
    report["failed"] = len(cases) - report["passed"]
    report["conversionStatus"] = "passed" if report["failed"] == 0 else "failed"
    report["unityComparisonSummary"] = dict(Counter(c["unityComparison"]["status"] for c in report["cases"]))
    report["blinkComparisonSummary"] = dict(Counter(
        c["unityComparison"].get("blinkComparison", {}).get("status", "not-run") for c in report["cases"]))
    if args.blink_smoke:
        report["blinkSummary"] = dict(Counter(c["blink"]["status"] for c in report["cases"]))
    report["validationSummary"] = dict(Counter(c["validationStatus"] for c in report["cases"]))
    report["status"] = next((s for s in ("failed", "incomplete") if report["validationSummary"].get(s)), "passed")
    report["finishedUtc"] = datetime.now(timezone.utc).isoformat()
    write_json(root / "report.json", report)
    print(f"Conversion passed {report['passed']}/{len(cases)}; validation: {report['status']}; packages: {packages}", flush=True)
    print(f"Unity comparison: {report['unityComparisonSummary']}", flush=True)
    return 0 if report["status"] == "passed" else 1


if __name__ == "__main__":
    sys.exit(main())
