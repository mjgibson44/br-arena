// The arena maps: built levels of buildings several floors high, halls,
// bridges and ramps, as against the pit's open sand.
//
// "Foundry" is the deathmatch arena: a walled square two hundred metres
// across, the same in each quarter turned about the middle, so that no
// corner is better than another. In the middle stands a tower five floors
// high; long bridges run from its third floor to a hall in the middle of
// each side, and from the halls' roofs more bridges run on to the tall
// buildings in the corners. Between them all, on the ground, are a
// courtyard in each quarter and streets along the walls.
//
// "Citadel" is the battle royale arena: an open plain dotted with towers,
// houses, long halls, pairs of towers joined by a bridge, covered passages,
// platforms on stilts and walls, round a fort in the middle (a keep six
// floors high, with a wing on each side reached by a bridge from it), with
// weapons lying about all of it. Its ground falls away from the outside in,
// as the pit's does, and everything standing on it goes too, a building at
// a time.
//
// Both are generated from code alone (Citadel from a fixed seed), so every
// machine builds the same ones.

import { GLIDE_RADIUS, PLAYER_MAX_HEALTH } from '../constants';
import type { ArenaData, Beacon, MapData, RGB, WeaponSpot } from '../mapdef';
import { Rng } from '../rng';
import type { TargetDef } from '../targets';
import { Heightfield, noise2 } from '../terrain';
import { type GameMode, type SpawnPoint, W_LASER, W_RAIL, W_ROCKET, W_SHOTGUN, type WeaponId, teamGame, teamSizeOf } from '../types';
import { vec3, vnormalize } from '../vec';
import { Builder, STOREY, building, rampTo, turn, turnBlock } from './build';

/** What blocks are drawn in, by their `tone`. */
const TONES: RGB[] = [
  [0.3, 0.29, 0.34], // 0 outer walls: dark
  [0.62, 0.5, 0.4], // 1 towers: warm stone
  [0.52, 0.47, 0.44], // 2 houses and halls
  [0.38, 0.42, 0.5], // 3 floors, roofs, bridges: cool metal
  [0.58, 0.54, 0.5], // 4 pillars and cover
  [0.66, 0.58, 0.46], // 5 ramps
  [0.45, 0.49, 0.56], // 6 the great towers in the middle: blue-grey
  [0.27, 0.31, 0.38], // 7 rails: dark metal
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

/** Low sun and dusk sky, as in the pit. */
function lighting(): Pick<MapData, 'sunDir' | 'sunColor' | 'skyColor' | 'ambientColor'> {
  const sunDir = vec3(0.8, 0.25, -0.54);
  vnormalize(sunDir, sunDir);
  return { sunDir, sunColor: [1.25, 0.62, 0.34], skyColor: [0.25, 0.27, 0.48], ambientColor: [0.1, 0.09, 0.16] };
}

/** How a building of each sort is coloured. */
const TOWER = { wallTone: 1, floorTone: 3, rampTone: 5 } as const;
const HOUSE = { wallTone: 2, floorTone: 3, rampTone: 5 } as const;
const GREAT = { wallTone: 6, floorTone: 3, rampTone: 5 } as const;

// --- Foundry: the deathmatch arena ------------------------------------------------

/** Half the width of Foundry, wall to wall. */
const FOUNDRY_HALF = 100;
const WALL_HEIGHT = 56;

/**
 * One quarter of Foundry: turned about the middle four times, it is all of
 * it (the tower in the middle is the same from every side, and is built
 * once). Returns where things go in this quarter, as [x, y, z].
 */
function foundryQuarter(B: Builder): { spawns: number[][]; medkits: number[][]; weapons: [number, number, number, number][] } {
  const H = FOUNDRY_HALF;
  // The outer wall along this side, and its corner (the next side's wall stops short of it).
  B.box(H, -2, -H, H + 4, WALL_HEIGHT, H + 4, 0);

  // The hall in the middle of the side: three floors, a ground floor to run
  // through from end to end, a bridge from the tower into its third floor,
  // and bridges from its roof to the corner buildings either side.
  building(B, { cx: 74, cz: 0, hx: 10, hz: 22, base: 0, storeys: 3, ...HOUSE, doors: [
    { side: 'x-', storey: 2, at: 0 },
    { side: 'z-', storey: 3, at: 75 },
    { side: 'z+', storey: 3, at: 75 },
  ] });
  // From the tower's third floor to the hall's.
  B.bridge(20, -3, 64, 3, 2 * STOREY, 3, 7);

  // The corner building: four floors, with bridges in at the top floor from the halls' roofs.
  building(B, { cx: 72, cz: 72, hx: 18, hz: 18, base: 0, storeys: 4, ...TOWER, doors: [
    { side: 'z-', storey: 3, at: 75 },
    { side: 'x-', storey: 3, at: 75 },
  ] });
  B.bridge(72, 22, 78, 54, 3 * STOREY, 3, 7);
  B.bridge(22, 72, 54, 78, 3 * STOREY, 3, 7);

  // The courtyard: a kiosk with a roof to stand on, a wall and a pillar to fight round.
  building(B, { cx: 40, cz: 40, hx: 6, hz: 6, base: 0, storeys: 1, stairs: false, ...HOUSE });
  B.box(24, -1, 56, 26, 2.4, 70, 4);
  B.box(56, -1, 34, 59, 10, 37, 4);
  B.box(30, -1, 24, 33, 3, 27, 4);
  // Cover in the street behind the hall.
  B.box(90, -1, 30, 94, 3, 34, 4);
  B.box(88, -1, -40, 92, 2.2, -32, 4);

  return {
    spawns: [
      [30, 0, 16],
      [92, 0, 44],
      [80, STOREY, 66],
      [74, 2 * STOREY, 10],
      [8, 0, 8],
      [40, STOREY, 40],
    ],
    medkits: [
      [74, 0, 0],
      [10, 3 * STOREY, -10],
      [20, 0, 34],
    ],
    // [x, y, z, which weapon, from the even quarters and then the odd]
    weapons: [
      [72, 4 * STOREY, 72, 0],
      [74, STOREY, 0, 1],
      [66, 0, 80, 2],
    ],
  };
}

export function buildFoundry(): MapData {
  const B = new Builder();
  // The tower in the middle: five floors, a ramp up from each round the walls, and a door on each side of its third floor for the bridges.
  building(B, { cx: 0, cz: 0, hx: 20, hz: 20, base: 0, storeys: 5, ...GREAT, doors: [
    { side: 'x+', storey: 2, at: 0 },
    { side: 'x-', storey: 2, at: 0 },
    { side: 'z+', storey: 2, at: 0 },
    { side: 'z-', storey: 2, at: 0 },
  ] });
  const Q = new Builder();
  const quarter = foundryQuarter(Q);
  for (let k = 0; k < 4; k++) for (const b of Q.blocks) B.blocks.push(turnBlock(b, k));

  const weapons: WeaponSpot[] = [{ pos: vec3(0, 5 * STOREY, 0), weapon: W_ROCKET }];
  const medkits = [vec3(0, 0, 0)];
  const spawns: SpawnPoint[] = [];
  // Which weapon lies where: by the place, in the even quarters and in the odd.
  const kinds: WeaponId[][] = [
    [W_RAIL, W_ROCKET],
    [W_SHOTGUN, W_LASER],
    [W_LASER, W_SHOTGUN],
  ];
  for (let k = 0; k < 4; k++) {
    const at = (x: number, y: number, z: number) => {
      const [tx, tz] = turn(x, z, k);
      return vec3(tx, y, tz);
    };
    quarter.weapons.forEach(([x, y, z, i]) => weapons.push({ pos: at(x, y, z), weapon: kinds[i][k % 2] }));
    for (const [x, y, z] of quarter.medkits) medkits.push(at(x, y, z));
    for (const [x, y, z] of quarter.spawns) {
      const p = at(x, y, z);
      spawns.push({ pos: p, yaw: Math.atan2(p.x, p.z) });
    }
  }

  const terrain = ground('foundry', FOUNDRY_HALF + 40, 2, () => 0);
  const targets: TargetDef[] = [];
  for (let i = 0; i < 6; i++) {
    const s = spawns[(i * 5 + 3) % spawns.length].pos;
    targets.push({ kind: 'skier', radius: GLIDE_RADIUS, health: PLAYER_MAX_HEALTH, home: vec3(s.x, s.y, s.z) });
  }
  const arena: ArenaData = { blocks: B.blocks, weapons, medkits, tones: TONES, floor: FLOOR };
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

/** The lie of the land before anything is built on it: gently rolling, rising a little towards the edge. */
function citadelRaw(x: number, z: number, rim: number): number {
  const roll = (noise2(x / 140, z / 140, CITADEL_SEED) - 0.5) * 8;
  const edge = 10 * smooth((Math.hypot(x, z) - rim * 0.7) / (rim * 0.4));
  return roll + edge;
}

/** Ground levelled for a building: flat over (x0, z0)-(x1, z1) at `y`, easing back to the land round it. */
interface Pad {
  x0: number;
  z0: number;
  x1: number;
  z1: number;
  y: number;
}
const PAD_MARGIN = 4;
const PAD_BLEND = 16;

function padded(x: number, z: number, raw: number, pads: readonly Pad[]): number {
  let h = raw;
  for (const p of pads) {
    const dx = Math.max(p.x0 - PAD_MARGIN - x, 0, x - p.x1 - PAD_MARGIN);
    const dz = Math.max(p.z0 - PAD_MARGIN - z, 0, z - p.z1 - PAD_MARGIN);
    if (dx >= PAD_BLEND || dz >= PAD_BLEND) continue;
    const w = 1 - smooth(Math.hypot(dx, dz) / PAD_BLEND);
    if (w > 0) h += (p.y - h) * w;
  }
  return h;
}

/** Something to be built on Citadel: its sort, where, which way round, and how much ground it takes up (relative to its middle, as turned). */
interface Site {
  x: number;
  z: number;
  turns: number;
  /** Built at the origin, on ground at height 0, and then turned and moved into place. */
  build: (B: Builder) => [number, number, number][];
  rect: [number, number, number, number];
}

/** The bounds of a rectangle given relative to the middle, after turning it `k` quarter turns. */
function turnedRect(r: [number, number, number, number], k: number): [number, number, number, number] {
  const [ax, az] = turn(r[0], r[1], k);
  const [bx, bz] = turn(r[2], r[3], k);
  return [Math.min(ax, bx), Math.min(az, bz), Math.max(ax, bx), Math.max(az, bz)];
}

/** Every sort of thing Citadel is dotted with, each built at the origin; and where weapons lie in it. */
const CITADEL_KINDS: ((rng: Rng) => Omit<Site, 'x' | 'z' | 'turns'>)[] = [
  // A tower: four to six floors, square, with a ramp up from each floor.
  (rng) => {
    const h = rng.int(2) ? 11 : 12;
    const n = 4 + rng.int(3);
    return {
      rect: [-h, -h, h, h],
      build: (B) => {
        const b = building(B, { cx: 0, cz: 0, hx: h, hz: h, base: 0, storeys: n, ...TOWER });
        return [b.floors[0], b.floors[2], b.floors[n]];
      },
    };
  },
  // A house: two or three floors.
  (rng) => {
    const hx = 11 + rng.int(4);
    const hz = 10 + rng.int(2);
    const n = 2 + rng.int(2);
    return {
      rect: [-hx, -hz, hx, hz],
      build: (B) => {
        const b = building(B, { cx: 0, cz: 0, hx, hz, base: 0, storeys: n, ...HOUSE });
        return [b.floors[0], b.floors[1], b.floors[n]];
      },
    };
  },
  // A long hall, one floor or two: a corridor to run through from end to end.
  (rng) => {
    const hx = 22 + rng.int(5);
    const n = 1 + rng.int(2);
    return {
      rect: [-hx, -9, hx, 9],
      build: (B) => {
        const b = building(B, { cx: 0, cz: 0, hx, hz: 9, base: 0, storeys: n, ...HOUSE, groundDoors: ['x-', 'x+', 'z+'] });
        return [b.floors[0], b.floors[n]];
      },
    };
  },
  // Two towers with a bridge between their third floors.
  (rng) => {
    const n = 3 + rng.int(2);
    const doorsW = [{ side: 'x+' as const, storey: 2, at: 0 }];
    const doorsE = [{ side: 'x-' as const, storey: 2, at: 0 }];
    return {
      rect: [-32, -11, 32, 11],
      build: (B) => {
        const w = building(B, { cx: -21, cz: 0, hx: 11, hz: 11, base: 0, storeys: n, ...TOWER, doors: doorsW });
        const e = building(B, { cx: 21, cz: 0, hx: 11, hz: 11, base: 0, storeys: n, ...TOWER, doors: doorsE });
        B.bridge(-10, -3, 10, 3, 2 * STOREY, 3, 7);
        return [w.floors[0], e.floors[2], w.floors[n], e.floors[n]];
      },
    };
  },
  // A covered passage, with a ramp up the side to its roof.
  () => ({
    rect: [-20, -5, 20, 11],
    build: (B) => {
      const holes = [-12, 0, 12].map((c) => ({ u0: c - 2, u1: c + 2, v0: 1.4, v1: 3.6 }));
      B.wallZ(-5, -4, -20, 20, -1.5, 5, holes, 2);
      B.wallZ(4, 5, -20, 20, -1.5, 5, holes, 2);
      B.box(-20, 5, -5, 20, 6, 5, 3);
      // (Up beside it, and off sideways onto the roof at the top.)
      B.ramp(-14, -1, 5, 0, 6, 11, 'x+', 5);
      return [
        [0, 0, 0],
        [10, 6, 0],
      ];
    },
  }),
  // Walls to fight round: an L, and pillars.
  (rng) => {
    const a = 7 + rng.int(4);
    return {
      rect: [-a - 7, -12, a + 7, 12],
      build: (B) => {
        B.box(-a, -2, -1, a, 5, 1, 4);
        B.box(-a, -2, 1, -a + 2, 5, a * 0.6, 4);
        for (const [px, pz, h] of [
          [a + 5, 8, 9],
          [-a - 5, -8, 13],
          [4, -10, 6],
        ]) {
          B.box(px - 1.6, -2, pz - 1.6, px + 1.6, h, pz + 1.6, 4);
        }
        return [
          [2, 0, 4],
          [a + 5, 9, 8],
        ];
      },
    };
  },
  // A platform on stilts, with a ramp up and a low wall along one side of it.
  (rng) => {
    const h = 8 + rng.int(5);
    const w = 11;
    const len = (h + 1) * 2;
    return {
      rect: [-w - len, -w, w, w],
      build: (B) => {
        B.box(-w, h - 1, -w, w, h, w, 3);
        for (let k = 0; k < 4; k++) {
          const [ax, az] = turn(w - 3, w - 3, k);
          const [bx, bz] = turn(w - 1, w - 1, k);
          B.box(Math.min(ax, bx), -2, Math.min(az, bz), Math.max(ax, bx), h - 1, Math.max(az, bz), 4);
        }
        rampTo(B, 0, 0, w, 3, 0, h, 'x+', 5);
        B.box(w - 1, h, -w, w, h + 1.2, w, 4);
        return [
          [0, h, 0],
          [0, 0, 0],
        ];
      },
    };
  },
];

/** How likely each of those is, out of ten. */
const KIND_ODDS = [0, 0, 1, 1, 1, 2, 2, 3, 4, 5, 6];

/**
 * The fort in the middle: a keep six floors high, with a door on each side of
 * its third floor and a bridge from each door to the roof of a wing, and a
 * bastion in each corner between the wings.
 */
function fort(B: Builder): [number, number, number][] {
  const spots: [number, number, number][] = [];
  const keep = building(B, { cx: 0, cz: 0, hx: 20, hz: 20, base: 0, storeys: 6, ...GREAT, doors: [
    { side: 'x+', storey: 2, at: 0 },
    { side: 'x-', storey: 2, at: 0 },
    { side: 'z+', storey: 2, at: 0 },
    { side: 'z-', storey: 2, at: 0 },
  ] });
  spots.push(keep.floors[0], keep.floors[3], keep.floors[6]);
  const Q = new Builder();
  const wing = building(Q, { cx: 52, cz: 0, hx: 12, hz: 12, base: 0, storeys: 2, ...HOUSE, doors: [{ side: 'x-', storey: 2, at: 0 }] });
  Q.bridge(20, -3, 40, 3, 2 * STOREY, 3, 7);
  const bastion = building(Q, { cx: 48, cz: 48, hx: 8, hz: 8, base: 0, storeys: 1, stairs: false, ...TOWER });
  for (let k = 0; k < 4; k++) {
    for (const b of Q.blocks) B.blocks.push(turnBlock(b, k));
    for (const [x, y, z] of [wing.floors[0], wing.floors[2], bastion.floors[1]]) {
      const [tx, tz] = turn(x, z, k);
      spots.push([tx, y, tz]);
    }
  }
  return spots;
}

/**
 * Everything on Citadel: the fort in the middle, and round it on a loose grid
 * all kinds of smaller things, none of them in another's way. The ground
 * under each is levelled for it.
 */
function citadelLayout(rim: number): { blocks: Builder; spots: [number, number, number][]; pads: Pad[] } {
  const rng = new Rng(CITADEL_SEED);
  const raw = (x: number, z: number) => citadelRaw(x, z, rim);
  const taken: [number, number, number, number][] = [[-68, -68, 68, 68]];
  const sites: Site[] = [];
  const step = 64;
  const reach = rim - 80;
  for (let gz = -reach; gz <= reach; gz += step) {
    for (let gx = -reach; gx <= reach; gx += step) {
      const x = gx + rng.range(-10, 10);
      const z = gz + rng.range(-10, 10);
      const kind = CITADEL_KINDS[KIND_ODDS[rng.int(KIND_ODDS.length)]](rng);
      const turns = rng.int(4);
      const r = turnedRect(kind.rect, turns);
      const rect: [number, number, number, number] = [r[0] + x, r[1] + z, r[2] + x, r[3] + z];
      // Clear of everything else, and all of it inside the ring everyone starts on.
      const far = Math.max(...[[rect[0], rect[1]], [rect[2], rect[1]], [rect[0], rect[3]], [rect[2], rect[3]]].map(([a, b]) => Math.hypot(a, b)));
      if (far > reach + 20 || Math.hypot(x, z) < 90) continue;
      const gap = 8;
      if (taken.some((t) => rect[0] < t[2] + gap && rect[2] > t[0] - gap && rect[1] < t[3] + gap && rect[3] > t[1] - gap)) continue;
      taken.push(rect);
      sites.push({ x, z, turns, build: kind.build, rect });
    }
  }

  const pads: Pad[] = [{ x0: -68, z0: -68, x1: 68, z1: 68, y: raw(0, 0) }];
  for (const s of sites) pads.push({ x0: s.rect[0], z0: s.rect[1], x1: s.rect[2], z1: s.rect[3], y: raw(s.x, s.z) });

  const B = new Builder();
  const spots: [number, number, number][] = [];
  const place = (x: number, y: number, z: number, turns: number, build: (B: Builder) => [number, number, number][]): void => {
    const local = new Builder();
    const here = build(local);
    for (const b of local.blocks) {
      const t = turnBlock(b, turns);
      t.min = [t.min[0] + x, t.min[1] + y, t.min[2] + z];
      t.max = [t.max[0] + x, t.max[1] + y, t.max[2] + z];
      t.anchor = [x, z];
      B.blocks.push(t);
    }
    for (const [sx, sy, sz] of here) {
      const [tx, tz] = turn(sx, sz, turns);
      spots.push([tx + x, sy + y, tz + z]);
    }
  };
  place(0, pads[0].y, 0, 0, fort);
  sites.forEach((s, i) => place(s.x, pads[i + 1].y, s.z, s.turns, s.build));
  return { blocks: B, spots, pads };
}

export function buildCitadel(mode: GameMode, bots: number): MapData {
  const teams = teamGame(mode);
  const scale = teams ? 1.5 : 1;
  const rim = CITADEL_RIM * scale;
  const extent = rim + 160;
  const { blocks, spots, pads } = citadelLayout(rim);
  const terrain = ground(`citadel ${rim}`, extent, 4, (x, z) => padded(x, z, citadelRaw(x, z, rim), pads));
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
  const weapons: WeaponSpot[] = spots.map(([x, y, z]) => ({ pos: vec3(x, y, z), weapon: W_ROCKET }));
  const arena: ArenaData = { blocks: blocks.blocks, weapons, medkits: [], tones: TONES, floor: FLOOR };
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
