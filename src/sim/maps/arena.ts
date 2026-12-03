// The arena maps: built levels of walls, platforms, bridges and ramps, as
// against the pit's open sand.
//
// "Foundry" is the deathmatch arena: a walled square two hundred metres
// across, the same in each quarter turned about the middle, so that no
// corner is better than another. Over a sunken middle stands a platform,
// reached by bridges from a bunker in the middle of each side; towers stand
// in the corners, and catwalks run between them high along the walls.
//
// "Citadel" is the battle royale arena: an open plain dotted with towers,
// huts, platforms on stilts and walls, round a great fortified platform in
// the middle, with weapons lying about all of it. Its ground falls away from
// the outside in, as the pit's does, and everything standing on it goes too.
//
// Both are generated from code alone (Citadel from a fixed seed), so every
// machine builds the same ones.

import { GLIDE_RADIUS, PLAYER_MAX_HEALTH } from '../constants';
import type { ArenaData, Beacon, MapData, RGB, WeaponSpot } from '../mapdef';
import { Rng } from '../rng';
import type { BlockDef, RampDir } from '../solids';
import type { TargetDef } from '../targets';
import { Heightfield, noise2 } from '../terrain';
import { type GameMode, type SpawnPoint, W_LASER, W_RAIL, W_ROCKET, W_SHOTGUN, teamGame, teamSizeOf } from '../types';
import { vec3, vnormalize } from '../vec';

/** What blocks are drawn in, by their `tone`. */
const TONES: RGB[] = [
  [0.3, 0.29, 0.34], // 0 outer walls: dark
  [0.62, 0.5, 0.4], // 1 towers: warm stone
  [0.52, 0.47, 0.44], // 2 bunkers, huts
  [0.38, 0.42, 0.5], // 3 bridges, catwalks, slabs: cool metal
  [0.58, 0.54, 0.5], // 4 pillars and cover
  [0.66, 0.58, 0.46], // 5 ramps
];
const FLOOR: RGB = [0.55, 0.5, 0.46];

const smooth = (t: number): number => {
  const c = t < 0 ? 0 : t > 1 ? 1 : t;
  return c * c * (3 - 2 * c);
};

/** Ground already made, by name: it is the same every time, and shared by every match played on it. */
const made = new Map<string, Heightfield>();

/** A square heightfield `extent` metres to each side of the middle, from a height function: made once for each `name`. */
function ground(name: string, extent: number, cell: number, height: (x: number, z: number) => number): Heightfield {
  const had = made.get(name);
  if (had) return had;
  const cells = Math.round((extent * 2) / cell / 2) * 2;
  const n = cells + 1;
  const h = new Float32Array(n * n);
  const origin = (-cells * cell) / 2;
  for (let j = 0; j < n; j++) for (let i = 0; i < n; i++) h[j * n + i] = height(origin + i * cell, origin + j * cell);
  const field = new Heightfield(cells, cell, h);
  made.set(name, field);
  return field;
}

/** Turn a ramp's direction a quarter turn (x, z) -> (-z, x), `k` times. */
function turnDir(d: RampDir, k: number): RampDir {
  const order: RampDir[] = ['x+', 'z+', 'x-', 'z-'];
  return order[(order.indexOf(d) + k) % 4];
}

/** Turn a point a quarter turn about the middle, `k` times. */
function turn(x: number, z: number, k: number): [number, number] {
  for (let i = 0; i < k; i++) [x, z] = [-z, x];
  return [x, z];
}

/** Turn a block a quarter turn about the middle, `k` times. */
function turnBlock(b: BlockDef, k: number): BlockDef {
  const [ax, az] = turn(b.min[0], b.min[2], k);
  const [bx, bz] = turn(b.max[0], b.max[2], k);
  const out: BlockDef = {
    min: [Math.min(ax, bx), b.min[1], Math.min(az, bz)],
    max: [Math.max(ax, bx), b.max[1], Math.max(az, bz)],
    tone: b.tone,
  };
  if (b.ramp) out.ramp = turnDir(b.ramp, k);
  return out;
}

const box = (x0: number, y0: number, z0: number, x1: number, y1: number, z1: number, tone: number): BlockDef => ({
  min: [x0, y0, z0],
  max: [x1, y1, z1],
  tone,
});
const ramp = (x0: number, y0: number, z0: number, x1: number, y1: number, z1: number, dir: RampDir, tone = 5): BlockDef => ({
  min: [x0, y0, z0],
  max: [x1, y1, z1],
  ramp: dir,
  tone,
});

/** Low sun and dusk sky, as in the pit. */
function lighting(): Pick<MapData, 'sunDir' | 'sunColor' | 'skyColor' | 'ambientColor'> {
  const sunDir = vec3(0.8, 0.25, -0.54);
  vnormalize(sunDir, sunDir);
  return { sunDir, sunColor: [1.25, 0.62, 0.34], skyColor: [0.25, 0.27, 0.48], ambientColor: [0.1, 0.09, 0.16] };
}

// --- Foundry: the deathmatch arena ------------------------------------------------

/** Half the width of Foundry, wall to wall. */
const FOUNDRY_HALF = 100;
const WALL_HEIGHT = 50;

function foundryHeight(x: number, z: number): number {
  // Flat, but for the sunken middle under the platform.
  const r = Math.hypot(x, z);
  return -6 * (1 - smooth((r - 14) / 16));
}

/** One quarter of Foundry: turned about the middle four times, it is all of it. */
function foundryQuarter(): BlockDef[] {
  const H = FOUNDRY_HALF;
  return [
    // The wall along one side (they overlap at the corners).
    box(H, -8, -H - 4, H + 4, WALL_HEIGHT, H + 4, 0),
    // A tower in the corner, and a ramp up its side.
    box(66, -1, 66, 90, 16, 90, 1),
    ramp(68, -1, 34, 76, 16, 66, 'z+'),
    // A bunker in the middle of the side, with a ramp up each end.
    box(72, -1, -9, 88, 10, 9, 2),
    ramp(74, -1, 9, 86, 10, 29, 'z-'),
    ramp(74, -1, -29, 86, 10, -9, 'z+'),
    // A bridge from the bunker over the middle to the platform.
    box(9, 9, -3, 72, 10, 3, 3),
    // A catwalk high along the wall, from tower to tower.
    box(82, 15, -66, 88, 16, 66, 3),
    // A leg under the middle platform.
    box(5, -7, 5, 8, 9, 8, 4),
    // Cover on the floor: a low wall, a tall pillar, a hut.
    box(30, -1, 20, 46, 4, 23, 4),
    box(40, -1, 40, 44, 14, 44, 4),
    box(48, -1, -56, 58, 6, -46, 2),
  ];
}

export function buildFoundry(): MapData {
  const blocks: BlockDef[] = [];
  const quarter = foundryQuarter();
  for (let k = 0; k < 4; k++) for (const b of quarter) blocks.push(turnBlock(b, k));
  // The platform over the middle.
  blocks.push(box(-9, 9, -9, 9, 10, 9, 3));

  const weapons: WeaponSpot[] = [{ pos: vec3(0, 10, 0), weapon: W_ROCKET }];
  const medkits = [vec3(0, -6, 16)];
  const spawns: SpawnPoint[] = [];
  for (let k = 0; k < 4; k++) {
    const at = (x: number, y: number, z: number) => {
      const [tx, tz] = turn(x, z, k);
      return vec3(tx, y, tz);
    };
    // The towers: rails on two, blasts on the others. The bunkers: scatter guns and arc beams.
    weapons.push({ pos: at(78, 16, 78), weapon: k % 2 ? W_ROCKET : W_RAIL });
    weapons.push({ pos: at(80, 10, 0), weapon: k % 2 ? W_LASER : W_SHOTGUN });
    weapons.push({ pos: at(56, 0, 30), weapon: k % 2 ? W_SHOTGUN : W_LASER });
    medkits.push(at(40, 0, 8), at(92, 0, 40));
    if (k % 2) medkits.push(at(0, -6, 16));
    for (const [x, y, z] of [
      [30, 0, -40],
      [60, 0, 12],
      [85, 16, 0],
      [20, 0, 60],
    ] as const) {
      const p = at(x, y, z);
      spawns.push({ pos: p, yaw: Math.atan2(p.x, p.z) });
    }
  }

  const terrain = ground('foundry', FOUNDRY_HALF + 40, 2, foundryHeight);
  const targets: TargetDef[] = [];
  for (let i = 0; i < 6; i++) {
    const s = spawns[(i * 5 + 3) % spawns.length].pos;
    targets.push({ kind: 'skier', radius: GLIDE_RADIUS, health: PLAYER_MAX_HEALTH, home: vec3(s.x, s.y, s.z) });
  }
  const arena: ArenaData = { blocks, weapons, medkits, tones: TONES, floor: FLOOR };
  const ext = FOUNDRY_HALF + 40;
  return {
    name: 'Foundry',
    terrain,
    playRadius: FOUNDRY_HALF * 1.5,
    ceiling: WALL_HEIGHT - 4,
    spawns,
    targets,
    boundsMin: vec3(-ext, -60, -ext),
    boundsMax: vec3(ext, 200, ext),
    arena,
    ...lighting(),
    beacons: [],
  };
}

// --- Citadel: the battle royale arena ------------------------------------------------

/** How far out the solo game's ground goes; the team game's is half as big again. */
export const CITADEL_RIM = 420;
const CITADEL_SEED = 7;

function citadelHeight(x: number, z: number, rim: number): number {
  // Gently rolling, rising a little towards the edge.
  const roll = (noise2(x / 140, z / 140, CITADEL_SEED) - 0.5) * 8;
  const edge = 10 * smooth((Math.hypot(x, z) - rim * 0.7) / (rim * 0.4));
  return roll + edge;
}

/**
 * The structures of Citadel: a fort in the middle, and round it on a loose
 * grid all kinds of smaller things. Each puts its blocks in `blocks` and its
 * places for weapons in `spots`.
 */
function citadelLayout(rim: number, terrain: Heightfield): { blocks: BlockDef[]; spots: WeaponSpot[] } {
  const rng = new Rng(CITADEL_SEED);
  const blocks: BlockDef[] = [];
  const spots: WeaponSpot[] = [];
  const g = (x: number, z: number): number => terrain.height(x, z);
  const spot = (x: number, y: number, z: number): void => {
    spots.push({ pos: vec3(x, y, z), weapon: W_ROCKET });
  };
  const dirs: RampDir[] = ['x+', 'x-', 'z+', 'z-'];

  // The fort in the middle: a raised square with a ramp up each side and a keep on top.
  const base = g(0, 0);
  const top = base + 12;
  blocks.push(box(-24, base - 2, -24, 24, top, 24, 1));
  for (let k = 0; k < 4; k++) {
    blocks.push(turnBlock(ramp(24, base - 2, -5, 52, top, 5, 'x-'), k));
    // Walls round the top edge, with gaps where the ramps arrive.
    blocks.push(turnBlock(box(21, top, 8, 24, top + 3, 24, 4), k));
    blocks.push(turnBlock(box(21, top, -24, 24, top + 3, -8, 4), k));
    const [ax, az] = turn(14, 14, k);
    spot(ax, top, az);
    const [bx, bz] = turn(30, 30, k);
    spot(bx, base, bz);
  }
  blocks.push(box(-5, top, -5, 5, top + 18, 5, 0));
  spot(0, top + 18, 0);

  // Everything else, on a loose grid, clear of the fort and of the ring everyone starts on.
  const step = 64;
  const reach = rim - 80;
  for (let gz = -reach; gz <= reach; gz += step) {
    for (let gx = -reach; gx <= reach; gx += step) {
      const x = gx + rng.range(-14, 14);
      const z = gz + rng.range(-14, 14);
      const r = Math.hypot(x, z);
      if (r < 75 || r > reach) continue;
      const y = g(x, z);
      const kind = rng.int(6);
      const dir = dirs[rng.int(4)];
      if (kind === 0) {
        // A tower, and a ramp up to its top.
        const h = rng.range(14, 22);
        blocks.push(box(x - 7, y - 2, z - 7, x + 7, y + h, z + 7, 1));
        blocks.push(rampTo(x, z, 7, 4, y, y + h, dir));
        spot(x, y + h, z);
        const [sx, sz] = beside(x, z, 11, dir);
        spot(sx, y, sz);
      } else if (kind === 1) {
        // A hut: four walls with a doorway in each, a roof, and a ramp up to it.
        const w = 9;
        const t = 1.2;
        const h = 6;
        for (let k = 0; k < 4; k++) {
          // Each wall in two halves, with a doorway three metres wide between.
          const a = turnBlock(box(w - t, 0, -w, w, h, -1.6, 2), k);
          const b = turnBlock(box(w - t, 0, 1.6, w, h, w, 2), k);
          for (const piece of [a, b]) blocks.push(shift(piece, x, y - 1, z, 1));
        }
        blocks.push(box(x - w, y + h - 1, z - w, x + w, y + h, z + w, 3));
        blocks.push(rampTo(x, z, w, 4, y, y + h, dir));
        spot(x, y, z);
        spot(x + 3, y + h, z + 3);
      } else if (kind === 2) {
        // A cluster of pillars.
        const n = 3 + rng.int(3);
        for (let i = 0; i < n; i++) {
          const a = (i / n) * Math.PI * 2 + rng.range(-0.3, 0.3);
          const d = rng.range(6, 12);
          const px = x + Math.cos(a) * d;
          const pz = z + Math.sin(a) * d;
          const h = rng.range(5, 16);
          blocks.push(box(px - 1.6, y - 2, pz - 1.6, px + 1.6, y + h, pz + 1.6, 4));
        }
        spot(x, y, z);
      } else if (kind === 3) {
        // A platform on stilts, with a ramp up.
        const h = rng.range(8, 12);
        const w = 11;
        blocks.push(box(x - w, y + h - 1, z - w, x + w, y + h, z + w, 3));
        for (let k = 0; k < 4; k++) blocks.push(shift(turnBlock(box(w - 3, 0, w - 3, w - 1, h - 1, w - 1, 4), k), x, y, z, 2));
        blocks.push(rampTo(x, z, w, 4, y, y + h, dir));
        spot(x, y + h, z);
        spot(x, y, z);
      } else if (kind === 4) {
        // Walls: an L, to fight round.
        const along = rng.range(14, 22);
        blocks.push(box(x - along / 2, y - 2, z - 1, x + along / 2, y + 5, z + 1, 4));
        blocks.push(box(x - along / 2, y - 2, z + 1, x - along / 2 + 2, y + 5, z + along * 0.6, 4));
        spot(x, y, z + 4);
      } else {
        // A low bunker, open to the sky, with a ramp in.
        const w = 8;
        for (let k = 0; k < 3; k++) blocks.push(shift(turnBlock(box(w - 1.5, 0, -w, w, 4, w, 2), k), x, y, z, 2));
        blocks.push(shift(turnBlock(box(w - 1.5, 0, -w, w, 4, -2.5, 2), 3), x, y, z, 2));
        spot(x, y, z);
      }
    }
  }
  return { blocks, spots };
}

/** A copy of a block moved by (x, y, z), and made `grow` metres taller downwards (to sit into the ground). */
function shift(b: BlockDef, x: number, y: number, z: number, grow = 0): BlockDef {
  return { ...b, min: [b.min[0] + x, b.min[1] + y - grow, b.min[2] + z], max: [b.max[0] + x, b.max[1] + y, b.max[2] + z] };
}

/** Somewhere `d` metres off (x, z) on the side a ramp climbing `dir` comes up from. */
function beside(x: number, z: number, d: number, dir: RampDir): [number, number] {
  switch (dir) {
    case 'x+':
      return [x - d, z + d];
    case 'x-':
      return [x + d, z + d];
    case 'z+':
      return [x + d, z - d];
    default:
      return [x + d, z + d];
  }
}

/**
 * A ramp up to the edge of something square, `half` metres to each side of
 * (x, z), climbing `dir` from `y0` to `y1` at a little under 27 degrees, `w`
 * metres to each side of its middle line.
 */
function rampTo(x: number, z: number, half: number, w: number, y0: number, y1: number, dir: RampDir): BlockDef {
  const len = (y1 - y0) * 2;
  switch (dir) {
    case 'x+':
      return ramp(x - half - len, y0 - 1, z - w, x - half, y1, z + w, 'x+');
    case 'x-':
      return ramp(x + half, y0 - 1, z - w, x + half + len, y1, z + w, 'x-');
    case 'z+':
      return ramp(x - w, y0 - 1, z - half - len, x + w, y1, z - half, 'z+');
    default:
      return ramp(x - w, y0 - 1, z + half, x + w, y1, z + half + len, 'z-');
  }
}

export function buildCitadel(mode: GameMode, bots: number): MapData {
  const teams = teamGame(mode);
  const scale = teams ? 1.5 : 1;
  const rim = CITADEL_RIM * scale;
  const extent = rim + 160;
  const terrain = ground(`citadel ${rim}`, extent, 4, (x, z) => citadelHeight(x, z, rim));
  const { blocks, spots } = citadelLayout(rim, terrain);
  const size = teamSizeOf(mode);
  const count = teams ? Math.min(16, Math.max(2, Math.round((bots + 1) / size) * 4)) * size - 1 : bots;
  const targets: TargetDef[] = [];
  for (let i = 0; i < count; i++) targets.push({ kind: 'skier', radius: GLIDE_RADIUS, health: PLAYER_MAX_HEALTH, home: vec3(0, 0, 0) });
  const spawns: SpawnPoint[] = [];
  for (let k = 0; k < 8; k++) {
    const a = (k / 8) * Math.PI * 2;
    const x = Math.cos(a) * (rim - 30);
    const z = Math.sin(a) * (rim - 30);
    spawns.push({ pos: vec3(x, terrain.height(x, z), z), yaw: Math.atan2(x, z) });
  }
  const beacons: Beacon[] = [];
  for (let k = 0; k < 6; k++) {
    const a = ((k * 60 + 30) * Math.PI) / 180;
    beacons.push({ x: Math.cos(a) * rim, z: Math.sin(a) * rim, color: k % 2 ? [1.0, 0.35, 0.85] : [0.35, 0.85, 1.0], height: 420, radius: 4.5 });
  }
  const arena: ArenaData = { blocks, weapons: spots, medkits: [], tones: TONES, floor: FLOOR };
  return {
    name: 'Citadel',
    terrain,
    playRadius: rim - 10,
    ceiling: terrain.maxY + 70,
    spawns,
    targets,
    boundsMin: vec3(-extent, terrain.minY - 60 - terrain.collapseDepth, -extent),
    boundsMax: vec3(extent, terrain.maxY + 400, extent),
    royale: teams
      ? { ring: rim - 25, teamSize: size, rim, close: 330 }
      : { ring: rim - 25, teamSize: 1, rim, close: 210, curve: 2 },
    arena,
    ...lighting(),
    beacons,
  };
}

/** The arena map for a mode: Foundry for a deathmatch, Citadel for the rest. */
export function buildArena(mode: GameMode, bots: number): MapData {
  return mode === 'deathmatch' ? buildFoundry() : buildCitadel(mode, bots);
}
