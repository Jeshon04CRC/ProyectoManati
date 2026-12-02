"""Summarize episode CSVs from MLocomotionMetrics as JSON by height and target movement.

Exclude interrupted episodes from capture rates and retain completed failures.
Capture time and path efficiency use successful episodes. Optional metrics
remain null when a CSV lacks the column or all values are empty.
"""
import argparse
import csv
import json
from collections import defaultdict
from pathlib import Path
from statistics import mean


def number(row, key):
    value = row.get(key)
    return float(value) if value not in (None, "") else None


def average(rows, key):
    values = [value for row in rows if (value := number(row, key)) is not None]
    return mean(values) if values else None


def summarize(path):
    """Build one report with disjoint height bands and per-motion totals."""
    with Path(path).open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))
    groups = defaultdict(list)
    interrupted = 0
    for row in rows:
        if row["result"] == "Interrupted":
            interrupted += 1
            continue
        band = {"0": "Lower", "1": "Middle", "2": "Upper"}.get(row.get("height_band"), "Unclassified")
        motion = "Moving" if row["moving_target"] == "1" else "Static"
        groups[band + "/" + motion].append(row)
        groups["All/" + motion].append(row)
    result = {"file": str(path), "interrupted_excluded": interrupted, "groups": {}}
    for key, attempts in sorted(groups.items()):
        captures = [row for row in attempts if row["result"] == "Captured"]
        result["groups"][key] = {
            "attempts": len(attempts),
            "captures": len(captures),
            "success_percent": 100 * len(captures) / len(attempts),
            "mean_capture_seconds": average(captures, "seconds"),
            "mean_attempt_seconds": average(attempts, "seconds"),
            "mean_capture_path_efficiency": average(captures, "path_efficiency"),
            "mean_speed": average(attempts, "mean_speed"),
            "mean_speed_deviation": average(attempts, "speed_deviation"),
            "max_peak_acceleration": max((number(row, "peak_acceleration") or 0 for row in attempts), default=0)
                if any(row.get("peak_acceleration") for row in attempts) else None,
            "mean_obstacle_impacts": average(attempts, "obstacle_impacts"),
            "mean_total_reward": average(attempts, "total_reward"),
            "mean_contacts_per_attempt": average(attempts, "obstacle_contacts"),
            "mean_abrupt_actions_per_attempt": average(attempts, "abrupt_actions"),
            "failures": {name: sum(row["result"] == name for row in attempts) for name in ("Timeout", "TooFar", "Collision")},
        }
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv_files", nargs="+", type=Path)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    data = [summarize(path) for path in args.csv_files]
    text = json.dumps(data, indent=2, ensure_ascii=False, allow_nan=False)
    if args.output:
        args.output.write_text(text + "\n", encoding="utf-8")
    else:
        print(text)


if __name__ == "__main__":
    main()
