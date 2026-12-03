// The solid blocks of an arena map: walls, pillars, platforms, bridges and
// ramps, standing on (and over) the ground.
//
// Each block is a convex shape given by the planes that bound it: a box, or a
// wedge (a box whose top slopes up from nothing at one end to its full height
// at the other: a ramp). Anything can be swept against them: a point (a shot,
// a line of sight) or a player's box. A box is swept the way Quake does it:
// every plane of the block is pushed out by however far the box reaches
// towards it, and the box's reference point is traced against the bigger
// shape that makes.
//
// In a battle royale the ground falls away from the outside in, and the
// blocks go with it: each one sinks as far as the ground has under its middle.

import type { Trace } from './collision';
import type { Vec3 } from './vec';

/** Which way a ramp climbs: towards +x, -x, +z or -z. */
export type RampDir = 'x+' | 'x-' | 'z+' | 'z-';

export interface BlockDef {
  min: [number, number, number];
  max: [number, number, number];
  /** A ramp: its top rises from min y at one end to max y at the other, climbing this way. */
  ramp?: RampDir;
  /** Which of the map's colours it is drawn in. */
  tone?: number;
}

/** What is swept: a box around the reference point, from `lo` to `hi` above it and `half` to each side. */
export interface SweepBox {
  half: number;
  lo: number;
  hi: number;
}

/** A player: a box round the orb, standing on the point under it. */
export const PLAYER_BOX: SweepBox = { half: 1.2, lo: 0, hi: 3.6 };

interface Block {
  def: BlockDef;
  /** Planes, four numbers each (nx, ny, nz, d): inside is where n.p <= d. */
  planes: Float64Array;
  minX: number;
  minY: number;
  minZ: number;
  maxX: number;
  maxY: number;
  maxZ: number;
  cx: number;
  cz: number;
  /** How far it has sunk (battle royale). */
  sunk: number;
}

/** Fraction of a move held back from a surface, so that nothing ever ends up touching it exactly. */
const SKIN = 0.01;
/** The side of a cell of the grid blocks are filed under, metres. */
const CELL = 24;

function planesOf(d: BlockDef): Float64Array {
  const [x0, y0, z0] = d.min;
  const [x1, y1, z1] = d.max;
  const p: number[] = [1, 0, 0, x1, -1, 0, 0, -x0, 0, 1, 0, y1, 0, -1, 0, -y0, 0, 0, 1, z1, 0, 0, -1, -z0];
  if (d.ramp) {
    // The slope: through the bottom of the low end and the top of the high end.
    const h = y1 - y0;
    let nx = 0;
    let nz = 0;
    let len: number;
    let px: number;
    let pz: number;
    switch (d.ramp) {
      case 'x+':
        len = x1 - x0;
        nx = -h;
        px = x0;
        pz = z0;
        break;
      case 'x-':
        len = x1 - x0;
        nx = h;
        px = x1;
        pz = z0;
        break;
      case 'z+':
        len = z1 - z0;
        nz = -h;
        px = x0;
        pz = z0;
        break;
      default:
        len = z1 - z0;
        nz = h;
        px = x0;
        pz = z1;
        break;
    }
    const ny = len;
    const l = Math.hypot(nx, ny, nz);
    nx /= l;
    const nyn = ny / l;
    nz /= l;
    p.push(nx, nyn, nz, nx * px + nyn * y0 + nz * pz);
  }
  return new Float64Array(p);
}

export class Solids {
  private readonly blocks: Block[] = [];
  private readonly grid = new Map<number, number[]>();
  /** Stamps, so that a block filed under several cells is looked at once per query. */
  private readonly seen: Uint32Array;
  private stamp = 0;
  /** The highest top of any block (as built). */
  readonly top: number;

  constructor(readonly defs: readonly BlockDef[]) {
    let top = -Infinity;
    defs.forEach((def, i) => {
      const b: Block = {
        def,
        planes: planesOf(def),
        minX: def.min[0],
        minY: def.min[1],
        minZ: def.min[2],
        maxX: def.max[0],
        maxY: def.max[1],
        maxZ: def.max[2],
        cx: (def.min[0] + def.max[0]) / 2,
        cz: (def.min[2] + def.max[2]) / 2,
        sunk: 0,
      };
      this.blocks.push(b);
      if (b.maxY > top) top = b.maxY;
      // Filed with a margin, so that a box swept near one finds it.
      for (let gz = Math.floor((b.minZ - 4) / CELL); gz <= Math.floor((b.maxZ + 4) / CELL); gz++) {
        for (let gx = Math.floor((b.minX - 4) / CELL); gx <= Math.floor((b.maxX + 4) / CELL); gx++) {
          const key = gx * 65536 + gz;
          let list = this.grid.get(key);
          if (!list) this.grid.set(key, (list = []));
          list.push(i);
        }
      }
    });
    this.top = top;
    this.seen = new Uint32Array(defs.length);
  }

  get count(): number {
    return this.blocks.length;
  }

  /** How far each block has sunk, for drawing them: in the order they were given. */
  sunkOf(i: number): number {
    return this.blocks[i].sunk;
  }

  /** Let each block down as far as `sunk` says the ground under its middle has gone. */
  sink(sunk: (x: number, z: number) => number): void {
    for (const b of this.blocks) b.sunk = sunk(b.cx, b.cz);
  }

  /** Every block whose cell the box from (x0, z0) to (x1, z1) touches, each once. */
  private gather(x0: number, z0: number, x1: number, z1: number, out: number[]): void {
    out.length = 0;
    if (++this.stamp === 0xffffffff) {
      this.seen.fill(0);
      this.stamp = 1;
    }
    const gx0 = Math.floor(Math.min(x0, x1) / CELL);
    const gx1 = Math.floor(Math.max(x0, x1) / CELL);
    const gz0 = Math.floor(Math.min(z0, z1) / CELL);
    const gz1 = Math.floor(Math.max(z0, z1) / CELL);
    if ((gx1 - gx0 + 1) * (gz1 - gz0 + 1) > 4096) {
      // A very long reach: just look at all of them.
      for (let i = 0; i < this.blocks.length; i++) out.push(i);
      return;
    }
    for (let gz = gz0; gz <= gz1; gz++) {
      for (let gx = gx0; gx <= gx1; gx++) {
        const list = this.grid.get(gx * 65536 + gz);
        if (!list) continue;
        for (const i of list) {
          if (this.seen[i] === this.stamp) continue;
          this.seen[i] = this.stamp;
          out.push(i);
        }
      }
    }
  }

  /**
   * Sweep a point (`box` null) or a box from `start` to `end`. Fills in the
   * fraction of the way it got before meeting a block, and the normal of
   * what it met; a move that begins inside a block ignores that block, so
   * that anything caught in one can always get out.
   */
  trace(tr: Trace, start: Vec3, end: Vec3, box: SweepBox | null = null): Trace {
    const best = this.first(tr, start.x, start.y, start.z, end.x, end.y, end.z, box);
    tr.fraction = best;
    tr.endpos.x = start.x + (end.x - start.x) * best;
    tr.endpos.y = start.y + (end.y - start.y) * best;
    tr.endpos.z = start.z + (end.z - start.z) * best;
    return tr;
  }

  /** Does the segment pass through any block? */
  blocked(sx: number, sy: number, sz: number, ex: number, ey: number, ez: number): boolean {
    return this.first(null, sx, sy, sz, ex, ey, ez, null, true) < 1;
  }

  private first(
    tr: Trace | null,
    sx: number,
    sy: number,
    sz: number,
    ex: number,
    ey: number,
    ez: number,
    box: SweepBox | null,
    any = false,
  ): number {
    const half = box ? box.half : 0;
    const lo = box ? box.lo : 0;
    const hi = box ? box.hi : 0;
    if (tr) {
      tr.startSolid = false;
      tr.normal.x = 0;
      tr.normal.y = 0;
      tr.normal.z = 0;
    }
    const list = scratchList;
    // (Blocks are filed with a margin wider than any box: the cells the line passes through are enough.)
    this.gather(sx, sz, ex, ez, list);
    let best = 1;
    const minX = Math.min(sx, ex) - half;
    const maxX = Math.max(sx, ex) + half;
    const minY = Math.min(sy, ey) + lo;
    const maxY = Math.max(sy, ey) + hi;
    const minZ = Math.min(sz, ez) - half;
    const maxZ = Math.max(sz, ez) + half;
    for (const i of list) {
      const b = this.blocks[i];
      const s = b.sunk;
      // Quick rejection: the boxes round the move and the block do not meet.
      if (b.maxX < minX || b.minX > maxX || b.maxZ < minZ || b.minZ > maxZ || b.maxY - s < minY || b.minY - s > maxY) continue;
      const P = b.planes;
      let enter = -1;
      let leave = 1;
      let hitPlane = -1;
      let outside = false;
      let starts = true;
      for (let k = 0; k < P.length; k += 4) {
        const nx = P[k];
        const ny = P[k + 1];
        const nz = P[k + 2];
        // The plane, pushed out by how far the box reaches towards it, and down with the block.
        const d = P[k + 3] - ny * s + Math.abs(nx) * half + Math.abs(nz) * half - (ny > 0 ? ny * lo : ny * hi);
        const ds = nx * sx + ny * sy + nz * sz - d;
        const de = nx * ex + ny * ey + nz * ez - d;
        if (ds > 0) starts = false;
        if (ds > 0 && de >= 0) {
          outside = true;
          break;
        }
        if (ds <= 0 && de <= 0) continue;
        if (ds > de) {
          // Going in through this plane.
          const f = (ds - SKIN) / (ds - de);
          if (f > enter) {
            enter = f;
            hitPlane = k;
          }
        } else {
          const f = ds / (ds - de);
          if (f < leave) leave = f;
        }
      }
      if (outside || starts) continue;
      if (enter < leave && enter > -1 && hitPlane >= 0) {
        const f = enter < 0 ? 0 : enter;
        if (f < best) {
          best = f;
          if (tr) {
            tr.normal.x = P[hitPlane];
            tr.normal.y = P[hitPlane + 1];
            tr.normal.z = P[hitPlane + 2];
          }
          if (any) return best;
        }
      }
    }
    return best;
  }

  /**
   * The top of the highest block under (x, z) that is no higher than `y`
   * (as things are now, sunk or not); -Infinity if there is none.
   */
  floorAt(x: number, z: number, y = Infinity): number {
    const list = scratchList;
    this.gather(x, z, x, z, list);
    let best = -Infinity;
    for (const i of list) {
      const b = this.blocks[i];
      if (x < b.minX || x > b.maxX || z < b.minZ || z > b.maxZ) continue;
      const top = topOf(b, x, z) - b.sunk;
      if (top <= y + 1e-6 && top > best) best = top;
    }
    return best;
  }

  /** Is the point inside any block? */
  inside(x: number, y: number, z: number): boolean {
    const list = scratchList;
    this.gather(x, z, x, z, list);
    for (const i of list) {
      const b = this.blocks[i];
      if (x < b.minX || x > b.maxX || z < b.minZ || z > b.maxZ) continue;
      if (y > b.minY - b.sunk && y < topOf(b, x, z) - b.sunk) return true;
    }
    return false;
  }
}

/** The height of a block's top at (x, z), as built. */
function topOf(b: Block, x: number, z: number): number {
  const r = b.def.ramp;
  if (!r) return b.maxY;
  const h = b.maxY - b.minY;
  let t: number;
  switch (r) {
    case 'x+':
      t = (x - b.minX) / (b.maxX - b.minX);
      break;
    case 'x-':
      t = (b.maxX - x) / (b.maxX - b.minX);
      break;
    case 'z+':
      t = (z - b.minZ) / (b.maxZ - b.minZ);
      break;
    default:
      t = (b.maxZ - z) / (b.maxZ - b.minZ);
      break;
  }
  return b.minY + h * (t < 0 ? 0 : t > 1 ? 1 : t);
}

const scratchList: number[] = [];
