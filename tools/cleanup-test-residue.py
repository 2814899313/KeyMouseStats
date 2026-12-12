"""Remove only named KMS test sandboxes below the current Windows Temp root.

Default is a dry run. --apply records every deletion and any failures. Evidence,
source copies, test caches, screenshots and other project outputs are retained.
"""

import argparse
import datetime as dt
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys
import time


PREFIXES = (
    "SampleModeTests", "KmsBootTests", "KmsEpoch", "KmsEpochBoot", "KmsLedger",
    "KmsMigrateBoot", "KmsSchemaTests", "KmsWriterBoot", "MedalHistoryTests",
    "KeysRhythmBoot", "KeyMouseLong", "KeyMouseSaveTests", "KeyMouseBlock",
    "DashboardAdditions", "HoursRender", "InsightsRender", "ClickHeatRender",
    "KeysHealth", "AppsRender", "TrendRender", "KeysRender", "KeysRhythm",
    "TextRender", "WidgetStorage", "ActivityTimeTests", "AppActivityTests",
    "ClickHeatTests", "KmsDailyReportTests", "KeyMouseDataTests",
    "KeyMouseDistanceTests", "HanziHistory", "HanziForge", "HanziWallRender",
    "HanziWallTests", "KeyboardHeatTests", "MedalRime", "MedalExplore",
    "MedalLedger48", "MedalHallRender", "MedalHallTests", "MonthlyStorage",
    "MotionTests", "KeyMouseGuardRoundTrip", "KeyMouseGuardBad",
    "KeyMouseGuardLocked", "KeyMousePressTests", "KeyMouseHoldTests",
    "KeyMouseTodayTests", "Release100", "ShortcutTests", "StatisticsTests",
    "StorageUsage", "SegmentTray", "TimeInsightPhase1", "TimeInsightPhase2",
    "KmsTransitionGhost", "kms-period", "kms-poster", "kms-battery-test",
    "kms-battery-render", "kms-prefs-render", "kms-skin-dialog-render",
    "kms-themed-render", "kms-dashboard-render", "kms-mouse-dpi",
    "kms-range-test", "kms-v3-badge", "kms-fullscreen", "kms-perf",
    "kms-presentation", "kms-theme-pixel-tests", "kms-trend-filters",
    "kms-trend-repaint", "kms-test-run",
)
PATTERN = re.compile(
    r"(?:" + "|".join(re.escape(p) for p in PREFIXES)
    + r"|KmsWriter-[a-zA-Z0-9-]+|KmsMig-[a-zA-Z0-9-]+)-[0-9a-f]{32}(?:-other)?$"
)
NESTED_PATTERN = re.compile(r"(?:custom-render|custom-theme|icon-pack|page-icon|page-skins)-[0-9a-f]{32}$")


def linked(path):
    attributes = path.lstat().st_file_attributes
    return bool(attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT)


def native_path(path):
    value = str(path)
    if value.startswith("\\\\?\\"):
        return value
    return "\\\\?\\UNC\\" + value[2:] if value.startswith("\\\\") else "\\\\?\\" + value


def tree_size(path):
    size = count = 0
    stack = [native_path(path)]
    while stack:
        for entry in os.scandir(stack.pop()):
            info = entry.stat(follow_symlinks=False)
            if info.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT:
                raise ValueError("Refusing reparse point: " + entry.path)
            if entry.is_dir(follow_symlinks=False):
                stack.append(Path(entry.path))
            else:
                size += info.st_size
                count += 1
    return size, count


def check_scope(path, temp):
    if not path.is_relative_to(temp) or path == temp:
        raise ValueError("Refusing an out-of-scope path: " + str(path))
    current = path
    while current != temp:
        if linked(current):
            raise ValueError("Refusing reparse point: " + str(current))
        current = current.parent


def candidates(temp):
    def children(parent, nested=False):
        if not parent.is_dir() or linked(parent):
            return
        for entry in os.scandir(parent):
            path = Path(entry.path)
            if not entry.is_dir(follow_symlinks=False) or linked(path):
                continue
            if (NESTED_PATTERN if nested else PATTERN).fullmatch(entry.name):
                yield path

    yield from children(temp)
    yield from children(temp / "KeyMouseStatsTests", nested=True)
    root = temp / "opencode"
    yield from children(root)
    if root.is_dir() and not linked(root):
        # Only the known preflight temp roots belong to this test incident.
        # Other projects include deliberately unusual/long fixture paths.
        for entry in os.scandir(root):
            if re.fullmatch(r"kms-v3-preflight-\d{8}-\d{6}-[0-9a-f]{8}", entry.name):
                path = Path(entry.path)
                if entry.is_dir(follow_symlinks=False) and not linked(path):
                    yield from children(path / "temp")
                    yield from children(path / "temp" / "KeyMouseStatsTests", nested=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true")
    parser.add_argument("--report-directory", required=True, type=Path)
    args = parser.parse_args()
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    temp = Path(os.environ["TEMP"]).resolve()
    if args.apply:
        # Never remove a currently running sandbox. Fail closed if the process
        # query is unavailable; the caller can stop its test run and retry.
        for image in ("SampleModeTests.exe", "kms_test_runner.exe"):
            query = subprocess.run(["tasklist.exe", "/FI", "IMAGENAME eq " + image,
                                    "/FO", "CSV", "/NH"], check=True,
                                   capture_output=True, text=True)
            if image.lower() in query.stdout.lower():
                raise RuntimeError("Stop the running test before cleanup: " + image)
    report = args.report_directory.resolve()
    if report.is_relative_to(temp):
        raise ValueError("Keep the cleanup report outside Temp")
    report.mkdir(parents=True, exist_ok=False)
    before = shutil.disk_usage(temp)
    summary = {
        "started": dt.datetime.now().astimezone().isoformat(),
        "temp": str(temp), "apply": args.apply, "freeBefore": before.free,
        "directories": 0, "files": 0, "bytes": 0, "deleted": 0,
        "deletedBytes": 0, "failures": [], "groups": {},
    }
    paths = list(candidates(temp))
    with (report / "manifest.jsonl").open("x", encoding="utf-8") as log:
        for index, path in enumerate(paths, 1):
            row = {"path": str(path), "status": "planned"}
            try:
                check_scope(path, temp)
                size, count = tree_size(path)
                row.update(bytes=size, files=count)
                summary["directories"] += 1
                summary["files"] += count
                summary["bytes"] += size
                group = path.name.rsplit("-", 1)[0]
                if group not in summary["groups"]:
                    summary["groups"][group] = {"directories": 0, "bytes": 0}
                summary["groups"][group]["directories"] += 1
                summary["groups"][group]["bytes"] += size
                if args.apply:
                    # Flush the concrete target before deleting it. No wildcard
                    # removal and no traversal through junctions are permitted.
                    log.write(json.dumps(row, ensure_ascii=False) + "\n")
                    log.flush()
                    for attempt in range(3):
                        try:
                            check_scope(path, temp)
                            shutil.rmtree(native_path(path))
                            break
                        except OSError:
                            if attempt == 2:
                                raise
                            time.sleep(0.2)
                    row["status"] = "deleted"
                    summary["deleted"] += 1
                    summary["deletedBytes"] += size
            except (OSError, ValueError) as error:
                row.update(status="failed", error=str(error))
                summary["failures"].append(row)
            log.write(json.dumps(row, ensure_ascii=False) + "\n")
            if index % 2000 == 0:
                log.flush()
                (report / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
                print(json.dumps({"processed": index, "targets": len(paths),
                                  "deletedGiB": round(summary["deletedBytes"] / 2**30, 2)}, ensure_ascii=False), flush=True)
    summary.update(finished=dt.datetime.now().astimezone().isoformat(),
                   freeAfter=shutil.disk_usage(temp).free)
    if args.apply:
        summary["remaining"] = [str(p) for p in candidates(temp)]
    (report / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(summary, ensure_ascii=False), flush=True)
    return int(bool(summary["failures"] or summary.get("remaining")))


if __name__ == "__main__":
    raise SystemExit(main())
