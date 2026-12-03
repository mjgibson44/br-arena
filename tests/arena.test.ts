import { describe, expect, it } from 'vitest';
import { SWITCH_TIME, TICK_RATE, TUNING_ARENA, WEAPON_RESPAWN } from '../src/sim/constants';
import type { MapData } from '../src/sim/mapdef';
import { buildCitadel, buildFoundry } from '../src/sim/maps/arena';
import { type BlockDef, Solids } from '../src/sim/solids';
import type { TargetDef } from '../src/sim/targets';
import { Heightfield } from '../src/sim/terrain';
import { type GameEvent, TIER_DAMAGE, type UserCmd, W_LASER, W_ORB, W_RAIL, W_ROCKET, W_SHOTGUN, emptyCmd } from '../src/sim/types';
import { Rng } from '../src/sim/rng';
import { STOREY } from '../src/sim/maps/build';
import { PLAYER_BOX } from '../src/sim/solids';
import { type Vec3, vec3 } from '../src/sim/vec';
import { World } from '../src/sim/world';

/** Everything that is put somewhere: on a floor, and not inside a block. */
function misplaced(map: MapData): string[] {
  const s = new Solids(map.arena!.blocks);
  const bad: string[] = [];
  const t = map.terrain;
  const check = (what: string, x: number, y: number, z: number): void => {
    const f = Math.max(t.height(x, z), s.floorAt(x, z, y + 1));
    for (const h of [0.5, 2, 3.5]) if (s.inside(x, f + h, z)) bad.push(`${what} at ${x.toFixed(0)},${z.toFixed(0)} is in a block`);
    if (Math.abs(f - y) > 1.5) bad.push(`${what} at ${x.toFixed(0)},${z.toFixed(0)} is ${(y - f).toFixed(1)} m off the floor`);
  };
  map.spawns.forEach((p) => check('spawn', p.pos.x, p.pos.y, p.pos.z));
  map.arena!.weapons.forEach((p) => check('weapon', p.pos.x, p.pos.y, p.pos.z));
  map.arena!.medkits.forEach((p) => check('medkit', p.x, p.y, p.z));
  return bad;
}

/** Every pair of blocks that overlap (rather than just touch). */
function overlapping(blocks: readonly BlockDef[]): string[] {
  const bad: string[] = [];
  const e = 1e-3;
  const sorted = blocks.map((b, i) => ({ b, i })).sort((p, q) => p.b.min[0] - q.b.min[0]);
  for (let a = 0; a < sorted.length; a++) {
    const A = sorted[a].b;
    for (let c = a + 1; c < sorted.length && sorted[c].b.min[0] < A.max[0] - e; c++) {
      const C = sorted[c].b;
      if (C.min[1] < A.max[1] - e && C.max[1] > A.min[1] + e && C.min[2] < A.max[2] - e && C.max[2] > A.min[2] + e) {
        bad.push(`${JSON.stringify(A.min)}-${JSON.stringify(A.max)} and ${JSON.stringify(C.min)}-${JSON.stringify(C.max)}`);
        if (bad.length > 10) return bad;
      }
    }
  }
  return bad;
}

describe('arena maps', () => {
  for (const [label, build] of [
    ['Foundry', () => buildFoundry()],
    ['Citadel', () => buildCitadel('royale', 9)],
    ['Citadel (teams)', () => buildCitadel('teams', 9)],
  ] as const) {
    it(`${label}: every spawn, weapon and medkit stands on a floor, clear of the blocks`, () => {
      const map = build();
      expect(map.arena!.blocks.length).toBeGreaterThan(20);
      expect(map.arena!.weapons.length).toBeGreaterThan(8);
      expect(misplaced(map)).toEqual([]);
    });

    it(`${label}: no two blocks are in the same place`, () => {
      expect(overlapping(build().arena!.blocks)).toEqual([]);
    });
  }
});

/** A flat Arena with these blocks on it and these targets in it, and nothing to pick up. */
function flatArena(blocks: BlockDef[] = [], targets: TargetDef[] = []): MapData {
  const cells = 200;
  const cellSize = 2;
  const n = cells + 1;
  const half = (cells * cellSize) / 2;
  return {
    name: 'test arena',
    terrain: new Heightfield(cells, cellSize, new Float32Array(n * n)),
    playRadius: half - 20,
    ceiling: 300,
    spawns: [{ pos: vec3(0, 0, 0), yaw: 0 }],
    targets,
    boundsMin: vec3(-half, -50, -half),
    boundsMax: vec3(half, 400, half),
    sunDir: vec3(0, 1, 0),
    sunColor: [1, 1, 1],
    skyColor: [1, 1, 1],
    ambientColor: [0, 0, 0],
    beacons: [],
    arena: { blocks, weapons: [], medkits: [], tones: [[1, 1, 1]], floor: [0.5, 0.5, 0.5] },
  };
}

/** Facing +x. */
const EAST = -Math.PI / 2;

function run(w: World, cmd: UserCmd, seconds: number, each?: () => void): void {
  for (let i = Math.round(seconds * TICK_RATE); i > 0; i--) {
    each?.();
    w.step(cmd);
  }
}

const horizontal = (v: Vec3): number => Math.hypot(v.x, v.z);

/** Stand the player at (x, z), on whatever is there at or below `y`. */
const place = (w: World, x: number, z: number, y: number): void => (w as unknown as { placePlayer(x: number, z: number, yaw: number, y: number): void }).placePlayer(x, z, 0, y + 0.5);

describe('getting about Foundry', () => {
  it('never lets anyone into a wall, however they run, boost and burst about', () => {
    for (const seed of [1, 2]) {
      const w = new World(buildFoundry(), seed);
      const rng = new Rng(seed);
      const cmd = emptyCmd();
      let inside = 0;
      for (let i = 0; i < 60 * TICK_RATE; i++) {
        if (i % 40 === 0) {
          cmd.yaw = rng.range(-Math.PI, Math.PI);
          cmd.forward = rng.int(3) - 1;
          cmd.right = rng.int(3) - 1;
          cmd.boost = rng.next() < 0.3;
          cmd.burst = rng.next() < 0.05;
        }
        w.step(cmd);
        const o = w.player.origin;
        if (w.solids!.overlaps(o.x, o.y, o.z, { half: PLAYER_BOX.half - 0.05, lo: PLAYER_BOX.lo + 0.05, hi: PLAYER_BOX.hi - 0.05 })) inside++;
      }
      expect(inside).toBe(0);
    }
  });

  it('runs out of the tower along the bridge, and into the hall\'s third floor', () => {
    const w = new World(buildFoundry());
    place(w, 24, 0, 2 * STOREY);
    run(w, { ...emptyCmd(), forward: 1, yaw: EAST }, 3.5);
    const o = w.player.origin;
    expect(o.x).toBeGreaterThan(66);
    expect(o.y).toBeCloseTo(2 * STOREY, 1);
    expect(w.player.onGround).toBe(true);
  });

  it('runs up the hall\'s ramp from the ground floor to the next', () => {
    const w = new World(buildFoundry());
    // At the foot of the ramp along the hall's inner wall, which climbs towards +z.
    place(w, 68, -19.5, 0);
    let up = false;
    run(w, { ...emptyCmd(), forward: 1, yaw: Math.PI }, 2, () => {
      if (w.player.onGround && Math.abs(w.player.origin.y - STOREY) < 0.05) up = true;
    });
    expect(up).toBe(true);
  });
});

describe('running and jetting in the Arena', () => {
  it('gets up to running speed at once, and builds on it the longer you run', () => {
    const w = new World(flatArena());
    const cmd = { ...emptyCmd(), forward: 1, yaw: EAST };
    run(w, cmd, 0.5);
    const early = horizontal(w.player.velocity);
    expect(early).toBeGreaterThan(TUNING_ARENA.runSpeed * 0.95);
    run(w, cmd, 3);
    const later = horizontal(w.player.velocity);
    expect(later).toBeGreaterThan(early + 8);
    expect(later).toBeLessThanOrEqual(TUNING_ARENA.topSpeed + 0.01);
    expect(w.player.onGround).toBe(true);
    // Let go, and you stop.
    run(w, { ...cmd, forward: 0 }, 1.5);
    expect(horizontal(w.player.velocity)).toBeLessThan(1);
  });

  it('takes off on the booster (Space, as in the pit), and comes back down; the ski key does nothing', () => {
    const w = new World(flatArena());
    run(w, emptyCmd(), 0.3);
    run(w, { ...emptyCmd(), ski: true }, 0.3);
    expect(w.player.origin.y).toBeCloseTo(0, 3);
    expect(w.player.onGround).toBe(true);
    let top = 0;
    run(w, { ...emptyCmd(), boost: true }, 0.5, () => (top = Math.max(top, w.player.origin.y)));
    expect(top).toBeGreaterThan(1.5);
    expect(w.player.onGround).toBe(false);
    run(w, emptyCmd(), 4);
    expect(w.player.origin.y).toBeCloseTo(0, 1);
    expect(w.player.onGround).toBe(true);
  });

  it('bursts (Shift, as in the pit)', () => {
    const w = new World(flatArena());
    run(w, emptyCmd(), 0.3);
    run(w, { ...emptyCmd(), burst: true, yaw: EAST }, 1 / TICK_RATE);
    expect(w.player.velocity.x).toBeGreaterThan(30);
  });

  it('is stopped by a wall, however fast', () => {
    const w = new World(flatArena([{ min: [20, -1, -60], max: [22, 12, 60] }]));
    run(w, { ...emptyCmd(), forward: 1, yaw: EAST }, 4);
    expect(w.player.origin.x).toBeLessThan(20 - 1.1);
    expect(w.player.origin.x).toBeGreaterThan(15);
    // Nor by bursting into it, nor by pressing into it slowly, nor into its corner.
    run(w, { ...emptyCmd(), forward: 1, yaw: EAST, burst: true }, 2);
    expect(w.player.origin.x).toBeLessThan(20 - 1.1);
    for (const yaw of [EAST + 0.05, EAST - 0.05, EAST + 1.4, EAST - 1.4]) {
      run(w, { ...emptyCmd(), forward: 1, right: 0.02, yaw }, 3);
      expect(w.player.origin.x).toBeLessThan(20 - 1.1);
    }
  });

  it('runs up a ramp and onto what it leads to', () => {
    const w = new World(
      flatArena([
        { min: [10, -1, -6], max: [30, 6, 6], ramp: 'x+' },
        { min: [30, -1, -6], max: [150, 6, 6] },
      ]),
    );
    let on = false;
    run(w, { ...emptyCmd(), forward: 1, yaw: EAST }, 6, () => {
      const p = w.player.origin;
      if (p.x > 45 && p.x < 140 && w.player.onGround && Math.abs(p.y - 6) < 0.05) on = true;
    });
    expect(on).toBe(true);
  });
});

describe('the Arena\'s instant weapons', () => {
  /** A practice target `range` metres in front of the player (who faces +x), and a player carrying everything at `tier`. */
  function range(range: number, tier = 0): { w: World; hits: number[] } {
    const w = new World(flatArena([], [{ kind: 'sentry', radius: 0.5, health: 100000, pos: vec3(range, 0, 0), bob: 0 }]));
    w.botsShoot = false;
    w.player.arms = [tier, tier, tier, tier, tier];
    const hits: number[] = [];
    return { w, hits };
  }

  /** Change to `weapon`, wait for it to come up, aim at the target, and pull the trigger once. */
  function shoot(w: World, weapon: number, hits: number[], hold = 1 / TICK_RATE): void {
    const t = w.targets[0];
    const eye = w.player.origin.y + w.eyeHeight();
    const pitch = Math.atan2(t.pos.y - eye, t.pos.x - w.player.origin.x);
    run(w, { ...emptyCmd(), weapon, yaw: EAST, pitch }, SWITCH_TIME + 0.1);
    w.events.length = 0;
    run(w, { ...emptyCmd(), attack: true, yaw: EAST, pitch }, hold);
    run(w, { ...emptyCmd(), yaw: EAST, pitch }, 0.1);
    for (const e of w.events as GameEvent[]) if (e.type === 'hit') hits.push(e.damage);
  }

  it('hits with the rail lance at once, at any range, for its full damage', () => {
    const { w, hits } = range(250);
    shoot(w, W_RAIL, hits);
    expect(hits.length).toBe(1);
    // (Damage is told in whole points.)
    expect(Math.abs(hits[0] - w.weapons[W_RAIL].damage)).toBeLessThanOrEqual(1);
  });

  it('puts nearly every pellet of the scatter gun into someone close, and few into someone far', () => {
    const near = range(5);
    shoot(near.w, W_SHOTGUN, near.hits);
    const def = near.w.weapons[W_SHOTGUN];
    expect(near.hits.length).toBe(1);
    // (A practice target is smaller than a player: one or two may go wide of it.)
    expect(near.hits[0]).toBeGreaterThanOrEqual(def.damage * (def.pellets ?? 1) * 0.8);
    const far = range(60);
    shoot(far.w, W_SHOTGUN, far.hits);
    expect(far.hits.reduce((a, b) => a + b, 0)).toBeLessThan(near.hits[0] * 0.25);
  });

  it('reaches only so far with the arc beam', () => {
    const near = range(20);
    shoot(near.w, W_LASER, near.hits, 0.5);
    expect(near.hits.length).toBeGreaterThan(5);
    const far = range(45);
    shoot(far.w, W_LASER, far.hits, 0.5);
    expect(far.hits.length).toBe(0);
  });

  it('does more with a better tier of the same weapon', () => {
    for (const tier of [1, 2]) {
      const { w, hits } = range(100, tier);
      shoot(w, W_RAIL, hits);
      expect(Math.abs(hits[0] - w.weapons[W_RAIL].damage * TIER_DAMAGE[tier])).toBeLessThanOrEqual(1);
    }
  });

  it('does no more damage than the pit\'s own weapons do', () => {
    const w = new World(flatArena());
    const W = w.weapons;
    // The rail lance: what a blast orb's direct hit does, at its best.
    expect(W[W_RAIL].damage).toBe(W[W_ROCKET].damage);
    // The scatter gun, every pellet in: no more than that either.
    expect(W[W_SHOTGUN].damage * (W[W_SHOTGUN].pellets ?? 1)).toBeLessThanOrEqual(W[W_ROCKET].damage);
    // The arc beam, held on: no more a second than the repeater, every orb hitting.
    expect(W[W_LASER].damage / W[W_LASER].refire).toBeLessThanOrEqual(W[W_ORB].damage / W[W_ORB].refire);
  });

  it('will not change to a weapon that is not carried', () => {
    const { w } = range(50);
    w.player.arms = [-1, 0, -1, -1, -1];
    run(w, { ...emptyCmd(), weapon: W_RAIL }, 0.5);
    expect(w.player.weapon).toBe(W_ORB);
  });
});

describe('weapons and medkits lying about', () => {
  it('in a deathmatch: the map\'s own weapons, all common, and medkits', () => {
    const map = buildFoundry();
    const w = new World(map);
    const weapons = w.pickups.filter((p) => p.kind === 'weapon');
    expect(weapons.length).toBe(map.arena!.weapons.length);
    expect(weapons.every((p) => p.tier === 0)).toBe(true);
    expect(w.pickups.filter((p) => p.kind === 'medkit').length).toBe(map.arena!.medkits.length);
    // Nothing falls from the sky.
    w.botsShoot = false;
    run(w, emptyCmd(), 40);
    expect(w.pickups.some((p) => p.kind === 'health' || p.kind === 'damage')).toBe(false);
  });

  it('in a battle royale: anything, of any tier, the better ones rarer, and no medkits', () => {
    const w = new World(buildCitadel('royale', 9), 77);
    const weapons = w.pickups.filter((p) => p.kind === 'weapon');
    const count = (tier: number): number => weapons.filter((p) => p.tier === tier).length;
    expect(count(0)).toBeGreaterThan(count(1));
    expect(count(1)).toBeGreaterThan(count(2));
    expect(count(2)).toBeGreaterThan(0);
    expect(w.pickups.some((p) => p.kind === 'medkit')).toBe(false);
  });

  it('is picked up by running over it, goes straight into your hand, and is back in a while', () => {
    const w = new World(buildFoundry());
    w.botsShoot = false;
    const pk = w.pickups.find((p) => p.kind === 'weapon' && p.weapon === W_RAIL)!;
    const p = w.player;
    p.origin.x = pk.pos.x;
    p.origin.z = pk.pos.z;
    p.origin.y = w.floor(pk.pos.x, pk.pos.z, pk.pos.y);
    run(w, emptyCmd(), 0.2);
    expect(pk.active).toBe(false);
    expect(p.arms[W_RAIL]).toBe(0);
    expect(p.weapon).toBe(W_RAIL);
    expect(pk.respawnAt).toBeCloseTo(w.time + WEAPON_RESPAWN, 0);
  });

  it('is left where it lies if what you carry of that kind is as good', () => {
    const w = new World(buildCitadel('royale', 9), 77);
    w.botsShoot = false;
    const pk = w.pickups.find((p) => p.kind === 'weapon' && p.tier === 0 && p.weapon !== W_ORB)!;
    const p = w.player;
    p.arms[pk.weapon!] = 2;
    p.origin.x = pk.pos.x;
    p.origin.z = pk.pos.z;
    p.origin.y = w.floor(pk.pos.x, pk.pos.z, pk.pos.y);
    run(w, emptyCmd(), 0.2);
    expect(pk.active).toBe(true);
    expect(p.arms[pk.weapon!]).toBe(2);
  });
});
