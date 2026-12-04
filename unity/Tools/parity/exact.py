#!/usr/bin/env python3
"""Are two dumps of the simulation the same, number for number?

    exact.py web.jsonl unity.jsonl

Each is what apple/Tools/parity/dump.ts or unity/Tools/SimDump printed. Unlike
apple/Tools/parity/compare.py, which allows a little, this allows nothing: it is for
runs made with a tape (see check.sh), which have no excuse to differ.
"""
import json
import sys


def flat(v, path, out):
    if isinstance(v, dict):
        for k in v:
            flat(v[k], path + '.' + k, out)
    elif isinstance(v, list):
        for i, x in enumerate(v):
            flat(x, '%s[%d]' % (path, i), out)
    else:
        out.append((path, float(v)))


def main():
    a = open(sys.argv[1]).read().splitlines()
    b = open(sys.argv[2]).read().splitlines()
    numbers = 0
    for i, (x, y) in enumerate(zip(a, b)):
        fx, fy = [], []
        flat(json.loads(x), '', fx)
        flat(json.loads(y), '', fy)
        if len(fx) != len(fy):
            print('line %d: %d numbers against %d' % (i + 1, len(fx), len(fy)))
            return 1
        for (path, u), (_, v) in zip(fx, fy):
            numbers += 1
            if u != v:
                print('line %d %s: %r against %r' % (i + 1, path, u, v))
                return 1
    if len(a) != len(b):
        print('%d lines against %d' % (len(a), len(b)))
        return 1
    last = json.loads(a[-1])
    print('the same: %d lines, %d numbers, to tick %s' % (len(a), numbers, last.get('tick', '?')))
    return 0


if __name__ == '__main__':
    sys.exit(main())
