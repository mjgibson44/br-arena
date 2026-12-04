#!/usr/bin/env python3
"""Compare two simulation dumps (see apple/README.md): the web version's against the Swift one.

    compare.py web.jsonl swift.jsonl

Prints, for each field, the largest difference seen and the tick it was first seen to differ by more
than the tolerance. The two simulations are the same arithmetic in the same order, but JavaScript's
Math.hypot is not bit-for-bit a square root of a sum of squares, so the last digit of a number can
differ, and in a game about momentum a last digit grows. Agreement to many digits over the first
several seconds, and the same discrete events for as long as that lasts, is what a faithful port
looks like; exact equality for ever is not on offer.
"""
import json
import sys

TOLERANCE = 1e-6


def flat(prefix, v, out):
    if isinstance(v, list):
        for i, x in enumerate(v):
            flat(f"{prefix}[{i}]", x, out)
    else:
        out[prefix] = float(v)


def load(path):
    rows = []
    with open(path) as f:
        for raw in f:
            raw = raw.strip()
            if raw.startswith("{"):
                rows.append(json.loads(raw.replace("1e999", "1e308")))
    return rows


def main():
    a = load(sys.argv[1])
    b = load(sys.argv[2])
    if len(a) != len(b):
        print(f"different lengths: {len(a)} and {len(b)} lines")
    worst = {}
    first = {}
    last_exact = None
    for ra, rb in zip(a, b):
        fa, fb = {}, {}
        for k, v in ra.items():
            flat(k, v, fa)
        for k, v in rb.items():
            flat(k, v, fb)
        tick = ra.get("tick", "setup")
        same = True
        for k in fa:
            if k not in fb:
                print(f"{tick}: {k} missing from the second file")
                continue
            d = abs(fa[k] - fb[k])
            scale = max(1.0, abs(fa[k]))
            rel = d / scale
            name = k.split("[")[0]
            if rel > worst.get(name, (0, 0))[0]:
                worst[name] = (rel, tick)
            if rel > TOLERANCE:
                same = False
                first.setdefault(name, (tick, k, fa[k], fb[k]))
        if same:
            last_exact = tick
    print(f"lines compared: {min(len(a), len(b))}; last line within {TOLERANCE:g} everywhere: tick {last_exact}")
    for name in sorted(worst):
        rel, tick = worst[name]
        line = f"  {name:10s} largest difference {rel:.3e} (tick {tick})"
        if name in first:
            t, k, x, y = first[name]
            line += f"; first over tolerance at tick {t}: {k} {x!r} vs {y!r}"
        print(line)
    return 0


if __name__ == "__main__":
    sys.exit(main())
