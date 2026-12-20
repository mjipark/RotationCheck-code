"""Turn-to-hit time: how fast a participant hits a target after the turn that ends their search.

For every hit target that needed at least one turn, take the last turn logged for that
target (rotations.csv `t` is written when the turn finishes) and measure the time from
that moment to the hit (targets.csv `endT`). Hits are blocked while a turn runs, so the
value is never negative. Caution: Spring is ~94% of the way round at 0.35 s and Linear
only ~80%, so people can start aiming earlier in a Spring turn. Part of a Spring
advantage therefore comes from the motion profile itself, not from perception; report
it as "how soon the view is usable after a turn", not as pure re-orientation.

Usage: python3 analysis/reorientation.py Data/P02/P02_Spring_20261203_184347
       (the path without the _targets.csv / _rotations.csv suffix; several allowed)
"""
import csv, statistics, sys

def session(base):
    targets = list(csv.DictReader(open(base + "_targets.csv")))
    last_turn = {}
    for r in csv.DictReader(open(base + "_rotations.csv")):
        if r["target"] != "-1":
            last_turn[r["target"]] = float(r["t"])   # rows are in time order: keeps the last
    times = [float(t["endT"]) - last_turn[t["target"]]
             for t in targets if t["result"] == "hit" and t["target"] in last_turn]
    return targets[0]["participant"], targets[0]["condition"], times

if __name__ == "__main__":
    print("session                               n   median s   mean s")
    for base in sys.argv[1:]:
        p, c, x = session(base)
        name = base.split("/")[-1]
        print(f"{name:36s} {len(x):4d}   {statistics.median(x):6.3f}   {statistics.mean(x):6.3f}")
