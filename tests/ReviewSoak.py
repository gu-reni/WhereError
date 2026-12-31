"""Read-only review of Soak.ps1 output. Completion alone is not a leak verdict."""
import argparse
import csv
import math
from datetime import datetime
from pathlib import Path
from statistics import mean, median

ROLES = ("WhereError", "WhereErrorSensors", "Tray")


def review(rows, expected=480, seconds=60):
    n, extra = divmod(len(rows), len(ROLES))
    if not n or extra or n > expected:
        raise ValueError("incomplete or unexpected row count")
    previous = None
    ages = {}
    times = []
    groups = []
    for index in range(n):
        chunk = rows[3*index:3*index+3]
        group = {r["Role"]: r for r in chunk}
        if set(group) != set(ROLES) or len({r["At"] for r in chunk}) != 1:
            raise ValueError("missing role or inconsistent timestamp")
        moment = datetime.fromisoformat(chunk[0]["At"])
        if previous is not None:
            gap = (moment-previous).total_seconds()
            if gap < seconds-1 or gap > seconds+max(5, seconds*.1):
                raise ValueError(f"round {index+1} gap {gap} s")
        for role, r in group.items():
            values = [float(r[k]) for k in ("AgeSec", "MiB", "Handles", "CPU", "WriteKiB", "UptimeMin")]
            if not all(math.isfinite(x) and x >= 0 for x in values):
                raise ValueError("invalid counters")
            if int(r["Round"]) != index+1 or r["Healthy"] != "True" or values[0] >= 70:
                raise ValueError(f"round {index+1} health/sequence failure {role}")
            if role in ages and abs((values[-1]-ages[role])*60-gap) > 2:
                raise ValueError(f"uptime discontinuity {role}")
            ages[role] = values[-1]
        previous = moment
        times.append(moment)
        groups.append(group)

    def describe(values):
        result = (f"first {values[0]:g} peak {max(values):g} last {values[-1]:g} "
                  f"largest step down {max([0]+[a-b for a,b in zip(values,values[1:])]):.2f}")
        size = max(1, 1800//seconds)
        if n >= 3*size:
            blocks = [values[i:i+size] for i in range(size,n-size+1,size)]
            result += " post-warmup block minima " + ",".join(f"{min(b):g}" for b in blocks)
            result += f" median change {median(blocks[-1])-median(blocks[0]):+.2f}"
        return result

    def series(key, roles=ROLES):
        return [sum(float(g[r][key]) for r in roles) for g in groups]

    print("COMPLETE" if n == expected else "PARTIAL", f"{n}/{expected}", times[0], times[-1])
    print("CPU mean %.4f%% max age %.1fs" % (mean(series("CPU")), max(series("AgeSec", ("Tray",)))))
    print("overall MiB", describe(series("MiB")))
    for role in ROLES:
        for name in ("MiB", "Handles"):
            print(role, name, describe(series(name, (role,))))
    return n == expected


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("csv", type=Path)
    parser.add_argument("--rounds", type=int, default=480)
    parser.add_argument("--seconds", type=int, default=60)
    args = parser.parse_args()
    errors = Path(str(args.csv)+".err")
    if errors.exists() and errors.stat().st_size:
        raise SystemExit("Check nonempty Soak error log")
    with args.csv.open(encoding="utf-8-sig", newline="") as source:
        complete = review(list(csv.DictReader(source)), args.rounds, args.seconds)
    raise SystemExit(0 if complete else 2)
