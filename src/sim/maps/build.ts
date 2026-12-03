// What the arena maps are built from: walls with doorways and windows cut
// in them, floors with stairwells, whole buildings of several storeys with
// a ramp from each floor up to the next and a roof to stand on, and bridges
// from one building to another.
//
// Nothing built here overlaps anything else: walls meet at the corners
// without crossing, floors sit on the walls, ramps stand beside them, and a
// wall with holes in it is cut into as few solid pieces as leave the holes
// open. (Two blocks in the same place flicker where their faces meet, and
// are no use to anyone.)

import type { BlockDef, RampDir } from '../solids';

/** Floor to floor, metres. */
export const STOREY = 6;
/** How thick a floor is... */
export const SLAB = 1;
/** ...and a wall. */
export const WALL = 1;
/** A ramp from one floor to the next: this wide, and twice as long as it climbs (a little under 27 degrees). */
export const RAMP_W = 6;
export const RAMP_L = STOREY * 2;
/** A doorway: this wide and this high. */
export const DOOR_W = 6;
export const DOOR_H = 4.6;
const WINDOW_W = 4;
const WINDOW_SILL = 1.4;
const WINDOW_TOP = 4.2;
/** Windows are spaced about this far apart. */
const WINDOW_EVERY = 11;
/** The low wall round a roof. */
const PARAPET = 1.2;
/** A bridge's rails. */
const RAIL_H = 1;
const RAIL_W = 0.5;

export type Side = 'x-' | 'x+' | 'z-' | 'z+';
const TURNS: RampDir[] = ['x+', 'z+', 'x-', 'z-'];

/** Turn a direction (or the side it faces) a quarter turn (x, z) -> (-z, x), `k` times. */
export function turnDir<T extends RampDir>(d: T, k: number): T {
  return TURNS[(((TURNS.indexOf(d) + k) % 4) + 4) % 4] as T;
}

/** Turn a point a quarter turn about the middle, `k` times. */
export function turn(x: number, z: number, k: number): [number, number] {
  for (let i = 0; i < ((k % 4) + 4) % 4; i++) [x, z] = [-z, x];
  return [x, z];
}

/** Turn a block a quarter turn about the middle, `k` times. */
export function turnBlock(b: BlockDef, k: number): BlockDef {
  const [ax, az] = turn(b.min[0], b.min[2], k);
  const [bx, bz] = turn(b.max[0], b.max[2], k);
  const out: BlockDef = {
    min: [Math.min(ax, bx), b.min[1], Math.min(az, bz)],
    max: [Math.max(ax, bx), b.max[1], Math.max(az, bz)],
    tone: b.tone,
  };
  if (b.ramp) out.ramp = turnDir(b.ramp, k);
  if (b.anchor) out.anchor = turn(b.anchor[0], b.anchor[1], k);
  return out;
}

/** A gap in a wall or a floor: from u0 to u1 along it, and from v0 to v1 across it (up, for a wall). */
export interface Hole {
  u0: number;
  u1: number;
  v0: number;
  v1: number;
}

/**
 * Cut the rectangle [u0, u1] x [v0, v1] into solid pieces that leave the
 * holes open: strips across u, each as tall as it can be, with neighbouring
 * strips that are alike run together into one.
 */
export function cut(u0: number, u1: number, v0: number, v1: number, holes: readonly Hole[]): [number, number, number, number][] {
  const hs = holes
    .map((h) => ({ u0: Math.max(h.u0, u0), u1: Math.min(h.u1, u1), v0: Math.max(h.v0, v0), v1: Math.min(h.v1, v1) }))
    .filter((h) => h.u1 - h.u0 > 1e-6 && h.v1 - h.v0 > 1e-6);
  const us = [...new Set([u0, u1, ...hs.flatMap((h) => [h.u0, h.u1])])].sort((a, b) => a - b);
  const out: [number, number, number, number][] = [];
  let open: { a: number; b: number; solid: [number, number][] } | null = null;
  const flush = (): void => {
    if (!open) return;
    for (const [s0, s1] of open.solid) out.push([open.a, open.b, s0, s1]);
    open = null;
  };
  for (let i = 0; i + 1 < us.length; i++) {
    const a = us[i];
    const b = us[i + 1];
    if (b - a < 1e-6) continue;
    const mid = (a + b) / 2;
    const gaps = hs
      .filter((h) => h.u0 <= mid && h.u1 >= mid)
      .map((h) => [h.v0, h.v1] as [number, number])
      .sort((p, q) => p[0] - q[0]);
    const solid: [number, number][] = [];
    let at = v0;
    for (const [g0, g1] of gaps) {
      if (g0 > at + 1e-6) solid.push([at, g0]);
      if (g1 > at) at = g1;
    }
    if (v1 > at + 1e-6) solid.push([at, v1]);
    const same = open !== null && open.solid.length === solid.length && open.solid.every((s, k) => Math.abs(s[0] - solid[k][0]) < 1e-6 && Math.abs(s[1] - solid[k][1]) < 1e-6);
    if (same) open!.b = b;
    else {
      flush();
      open = { a, b, solid };
    }
  }
  flush();
  return out;
}

/** Where blocks are put as a map is built. */
export class Builder {
  readonly blocks: BlockDef[] = [];
  /** Battle royale: what is added from here on sinks as the ground under this point does. */
  anchor: [number, number] | undefined;

  box(x0: number, y0: number, z0: number, x1: number, y1: number, z1: number, tone: number): void {
    if (x1 - x0 < 1e-6 || y1 - y0 < 1e-6 || z1 - z0 < 1e-6) return;
    const b: BlockDef = { min: [x0, y0, z0], max: [x1, y1, z1], tone };
    if (this.anchor) b.anchor = [this.anchor[0], this.anchor[1]];
    this.blocks.push(b);
  }

  ramp(x0: number, y0: number, z0: number, x1: number, y1: number, z1: number, dir: RampDir, tone: number): void {
    const b: BlockDef = { min: [x0, y0, z0], max: [x1, y1, z1], ramp: dir, tone };
    if (this.anchor) b.anchor = [this.anchor[0], this.anchor[1]];
    this.blocks.push(b);
  }

  /** A wall from x0 to x1 thick, running from z0 to z1, from y0 up to y1, with holes in it (u along z, v up). */
  wallX(x0: number, x1: number, z0: number, z1: number, y0: number, y1: number, holes: readonly Hole[], tone: number): void {
    for (const [u0, u1, v0, v1] of cut(z0, z1, y0, y1, holes)) this.box(x0, v0, u0, x1, v1, u1, tone);
  }

  /** A wall from z0 to z1 thick, running from x0 to x1, from y0 up to y1, with holes in it (u along x, v up). */
  wallZ(z0: number, z1: number, x0: number, x1: number, y0: number, y1: number, holes: readonly Hole[], tone: number): void {
    for (const [u0, u1, v0, v1] of cut(x0, x1, y0, y1, holes)) this.box(u0, v0, z0, u1, v1, z1, tone);
  }

  /** A floor over (x0, z0)-(x1, z1), from y0 up to y1, with holes in it (u along x, v along z). */
  slab(x0: number, z0: number, x1: number, z1: number, y0: number, y1: number, holes: readonly Hole[], tone: number): void {
    for (const [u0, u1, v0, v1] of cut(x0, x1, z0, z1, holes)) this.box(u0, y0, v0, u1, y1, v1, tone);
  }

  /**
   * A bridge over (x0, z0)-(x1, z1) with its floor's top at `y`, running
   * along whichever way it is longer, with a rail down each side.
   */
  bridge(x0: number, z0: number, x1: number, z1: number, y: number, tone: number, railTone = tone): void {
    this.box(x0, y - SLAB, z0, x1, y, z1, tone);
    if (x1 - x0 >= z1 - z0) {
      this.box(x0, y, z0, x1, y + RAIL_H, z0 + RAIL_W, railTone);
      this.box(x0, y, z1 - RAIL_W, x1, y + RAIL_H, z1, railTone);
    } else {
      this.box(x0, y, z0, x0 + RAIL_W, y + RAIL_H, z1, railTone);
      this.box(x1 - RAIL_W, y, z0, x1, y + RAIL_H, z1, railTone);
    }
  }
}

/** A doorway in one side of a building, on one floor (or, on the roof, a gap in the low wall round it), centred at `at` along that side. */
export interface Door {
  side: Side;
  storey: number;
  at: number;
  width?: number;
}

export interface BuildingSpec {
  /** Its middle, and how far it reaches to each side of it (outside of the walls). */
  cx: number;
  cz: number;
  hx: number;
  hz: number;
  /** Where its ground floor is. */
  base: number;
  storeys: number;
  /** Doorways for bridges, which have to be just where they are put. (On the roof's storey, `storeys`, a gap in the low wall round it.) */
  doors?: Door[];
  /** Which sides have a doorway on the ground floor (all, if not given): put as near the middle of the side as there is room for. */
  groundDoors?: Side[];
  /** Windows on every floor (yes, if not given). */
  windows?: boolean;
  /** Ramps from each floor up to the next, and onto the roof (yes, if there is room). */
  stairs?: boolean;
  /** How far its walls go down into the ground. */
  sink?: number;
  wallTone: number;
  floorTone: number;
  rampTone: number;
}

export interface Built {
  /** The middle of each floor, from the ground up, and then of the roof: [x, y, z]. */
  floors: [number, number, number][];
  roof: number;
}

interface Slot {
  x0: number;
  z0: number;
  x1: number;
  z1: number;
  dir: RampDir;
  /** The side whose wall it runs along, and how much of that wall (along it) it takes up. */
  side: Side;
  u0: number;
  u1: number;
}

/** Where along a side things go: along z for the x sides, along x for the z sides. */
const alongZ = (side: Side): boolean => side === 'x-' || side === 'x+';

function slotOf(x0: number, z0: number, x1: number, z1: number, dir: RampDir, side: Side): Slot {
  const z = alongZ(side);
  return { x0, z0, x1, z1, dir, side, u0: z ? z0 : x0, u1: z ? z1 : x1 };
}

/** The places a building's ramps go, relative to its middle: four round the walls of a big square one, two otherwise. */
function slots(hx: number, hz: number): Slot[] {
  const ix = hx - WALL;
  const iz = hz - WALL;
  const L = RAMP_L;
  const W = RAMP_W;
  if (Math.abs(hx - hz) < 1e-6 && ix >= L + 7) {
    // Round and round, a quarter turn a floor.
    const first: Slot = slotOf(-ix + 4, -iz, -ix + 4 + L, -iz + W, 'x+', 'z-');
    const out: Slot[] = [];
    for (let k = 0; k < 4; k++) {
      const [ax, az] = turn(first.x0, first.z0, k);
      const [bx, bz] = turn(first.x1, first.z1, k);
      out.push(slotOf(Math.min(ax, bx), Math.min(az, bz), Math.max(ax, bx), Math.max(az, bz), turnDir(first.dir, k), turnDir(first.side, k)));
    }
    return out;
  }
  if (hx >= hz && ix >= L / 2 + 4 && iz * 2 >= W * 2 + 3) {
    return [slotOf(-ix + 4, -iz, -ix + 4 + L, -iz + W, 'x+', 'z-'), slotOf(ix - 4 - L, iz - W, ix - 4, iz, 'x-', 'z+')];
  }
  if (hz > hx && iz >= L / 2 + 4 && ix * 2 >= W * 2 + 3) {
    return [slotOf(-ix, -iz + 4, -ix + W, -iz + 4 + L, 'z+', 'x-'), slotOf(ix - W, iz - 4 - L, ix, iz - 4, 'z-', 'x+')];
  }
  return [];
}

const ALL_SIDES: Side[] = ['x-', 'x+', 'z-', 'z+'];

/** A building of `storeys` floors with a flat roof to stand on. */
export function building(B: Builder, s: BuildingSpec): Built {
  const { cx, cz, hx, hz, base, storeys: n } = s;
  const x0 = cx - hx;
  const x1 = cx + hx;
  const z0 = cz - hz;
  const z1 = cz + hz;
  const sink = s.sink ?? 1.5;
  const ramps = s.stairs === false ? [] : slots(hx, hz).map((q) => ({ ...q, x0: q.x0 + cx, x1: q.x1 + cx, z0: q.z0 + cz, z1: q.z1 + cz, u0: q.u0 + (alongZ(q.side) ? cz : cx), u1: q.u1 + (alongZ(q.side) ? cz : cx) }));
  const rampOf = (k: number): Slot | null => (ramps.length && k >= 0 && k < n ? ramps[k % ramps.length] : null);
  const floorY = (k: number): number => base + k * STOREY;
  // Along each side, the stretch inside the walls at its ends.
  const span = (side: Side): [number, number] => (alongZ(side) ? [z0 + WALL, z1 - WALL] : [x0 + WALL, x1 - WALL]);
  // What on a floor a doorway or a window must keep clear of: the ramp along that wall, and the stairwell in the floor by it.
  const blocked = (side: Side, k: number): [number, number][] => {
    const out: [number, number][] = [];
    for (const r of [rampOf(k), rampOf(k - 1)]) if (r && r.side === side) out.push([r.u0, r.u1]);
    return out;
  };
  const clear = (a: number, b: number, side: Side, k: number): boolean => {
    const [lo, hi] = span(side);
    if (a < lo + 0.5 - 1e-6 || b > hi - 0.5 + 1e-6) return false;
    return blocked(side, k).every(([p, q]) => b <= p + 1e-6 || a >= q - 1e-6);
  };

  // Every doorway: those asked for, just where they were asked for, and one on each side of the ground floor wherever it fits.
  const doors: { side: Side; storey: number; u0: number; u1: number }[] = [];
  for (const d of s.doors ?? []) {
    const w = d.width ?? DOOR_W;
    if (d.storey < n && !clear(d.at - w / 2, d.at + w / 2, d.side, d.storey)) {
      throw new Error(`a doorway on side ${d.side} of floor ${d.storey} of the building at ${cx},${cz} is in the way of its stairs`);
    }
    doors.push({ side: d.side, storey: d.storey, u0: d.at - w / 2, u1: d.at + w / 2 });
  }
  for (const side of s.groundDoors ?? ALL_SIDES) {
    const [lo, hi] = span(side);
    const mid = (lo + hi) / 2;
    for (let off = 0; off <= hi - lo; off += 0.5) {
      const c = [mid - off, mid + off].find((c) => clear(c - DOOR_W / 2, c + DOOR_W / 2, side, 0));
      if (c !== undefined) {
        doors.push({ side, storey: 0, u0: c - DOOR_W / 2, u1: c + DOOR_W / 2 });
        break;
      }
    }
  }

  const holesIn = (side: Side, k: number): Hole[] => {
    const yk = floorY(k);
    const bottom = k === 0 ? base - sink : yk;
    const holes: Hole[] = [];
    const mine = doors.filter((d) => d.side === side && d.storey === k);
    for (const d of mine) holes.push({ u0: d.u0, u1: d.u1, v0: bottom - 1, v1: yk + DOOR_H });
    if (s.windows !== false) {
      const [lo, hi] = span(side);
      const count = Math.max(1, Math.floor((hi - lo) / WINDOW_EVERY));
      for (let i = 0; i < count; i++) {
        const c = lo + ((i + 0.5) * (hi - lo)) / count;
        const a = c - WINDOW_W / 2;
        const b = c + WINDOW_W / 2;
        if (!clear(a, b, side, k)) continue;
        if (mine.some((d) => b > d.u0 - 1 && a < d.u1 + 1)) continue;
        holes.push({ u0: a, u1: b, v0: yk + WINDOW_SILL, v1: yk + WINDOW_TOP });
      }
    }
    return holes;
  };

  // The walls of each floor, standing on the floor below (the ground floor's, in the ground).
  const wallsOf = (y0: number, y1: number, holes: (side: Side) => Hole[], tone: number): void => {
    B.wallX(x0, x0 + WALL, z0, z1, y0, y1, holes('x-'), tone);
    B.wallX(x1 - WALL, x1, z0, z1, y0, y1, holes('x+'), tone);
    B.wallZ(z0, z0 + WALL, x0 + WALL, x1 - WALL, y0, y1, holes('z-'), tone);
    B.wallZ(z1 - WALL, z1, x0 + WALL, x1 - WALL, y0, y1, holes('z+'), tone);
  };
  for (let k = 0; k < n; k++) {
    wallsOf(k === 0 ? base - sink : floorY(k), floorY(k + 1) - SLAB, (side) => holesIn(side, k), s.wallTone);
  }
  // The floors above the ground, and the roof, each with a stairwell over the ramp up to it.
  for (let k = 1; k <= n; k++) {
    const r = rampOf(k - 1);
    B.slab(x0, z0, x1, z1, floorY(k) - SLAB, floorY(k), r ? [{ u0: r.x0, u1: r.x1, v0: r.z0, v1: r.z1 }] : [], s.floorTone);
  }
  // The ramps.
  for (let k = 0; k < n; k++) {
    const r = rampOf(k);
    if (r) B.ramp(r.x0, floorY(k), r.z0, r.x1, floorY(k + 1), r.z1, r.dir, s.rampTone);
  }
  // The low wall round the roof, with gaps where bridges come in.
  const roof = floorY(n);
  wallsOf(
    roof,
    roof + PARAPET,
    (side) => doors.filter((d) => d.side === side && d.storey === n).map((d) => ({ u0: d.u0, u1: d.u1, v0: roof - 1, v1: roof + PARAPET + 1 })),
    s.wallTone,
  );

  const floors: [number, number, number][] = [];
  for (let k = 0; k <= n; k++) floors.push([cx, floorY(k), cz]);
  return { floors, roof };
}

/**
 * A ramp up to the edge of something square, `half` metres to each side of
 * (x, z), climbing `dir` from `y0` to `y1` (twice as long as it climbs), `w`
 * metres to each side of its middle line. It starts a little below `y0`, to
 * sit into the ground.
 */
export function rampTo(B: Builder, x: number, z: number, half: number, w: number, y0: number, y1: number, dir: RampDir, tone: number): [number, number, number, number] {
  const len = (y1 - y0 + 1) * 2;
  let r: [number, number, number, number];
  switch (dir) {
    case 'x+':
      r = [x - half - len, z - w, x - half, z + w];
      break;
    case 'x-':
      r = [x + half, z - w, x + half + len, z + w];
      break;
    case 'z+':
      r = [x - w, z - half - len, x + w, z - half];
      break;
    default:
      r = [x - w, z + half, x + w, z + half + len];
      break;
  }
  B.ramp(r[0], y0 - 1, r[1], r[2], y1, r[3], dir, tone);
  return r;
}
