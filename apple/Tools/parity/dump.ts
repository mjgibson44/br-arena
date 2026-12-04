// Prints the state of the web version's simulation under a fixed script of inputs, in the same
// format as Tools/SimDump prints the Swift one. See README.md in apple/.
//
//   node dump.js <deathmatch|royale> [ticks] [seed] [every]

import { DEFAULT_TUNING } from '../../../src/ui/settings';
import { applyTuning } from '../../../src/net/setup';
import { TICK_DT } from '../../../src/sim/constants';
import { buildDuneSea, buildTerrain } from '../../../src/sim/maps/duneSea';
import { type UserCmd } from '../../../src/sim/types';
import { World } from '../../../src/sim/world';

const args = process.argv.slice(2);
const mode = args[0] === 'royale' ? 'royale' : 'deathmatch';
const ticks = Number(args[1] ?? 2400);
const seed = Number(args[2] ?? 1337);
const every = Number(args[3] ?? 1);

const num = (v: number): string => (v === Infinity ? '1e999' : v === -Infinity ? '-1e999' : String(v));
const line = (fields: [string, string][]): void => {
  console.log('{' + fields.map(([k, v]) => `"${k}":${v}`).join(',') + '}');
};

const terrain = buildTerrain();
const probes: string[] = [];
for (const [x, z] of [
  [0, 0],
  [13.7, -402.25],
  [-611.5, 240.125],
  [880, 30],
  [1270, -1270],
  [301.3, 299.9],
]) {
  const s = { y: 0, nx: 0, ny: 1, nz: 0 };
  terrain.sample(x, z, s);
  probes.push(`[${num(terrain.height(x, z))},${num(s.y)},${num(s.nx)},${num(s.ny)},${num(s.nz)}]`);
}
line([
  ['minY', num(terrain.minY)],
  ['maxY', num(terrain.maxY)],
  ['probes', '[' + probes.join(',') + ']'],
]);

const map = buildDuneSea(mode, terrain, 9);
line([
  ['spawns', '[' + map.spawns.map((s) => `[${num(s.pos.x)},${num(s.pos.y)},${num(s.pos.z)},${num(s.yaw)}]`).join(',') + ']'],
  ['homes', '[' + map.targets.map((t) => `[${num(t.home!.x)},${num(t.home!.z)}]`).join(',') + ']'],
  ['ceiling', num(map.ceiling)],
]);

const world = new World(map, seed);
applyTuning(world, DEFAULT_TUNING);
world.events.length = 0;

const startYaw = world.player.yaw;
let eventCount = 0;
let hits = 0;
let playerDamage = 0;
for (let i = 0; i < ticks; i++) {
  const cmd: UserCmd = {
    ski: true,
    forward: 1,
    right: Math.floor(i / 400) % 4 === 3 ? 1 : 0,
    yaw: startYaw + 0.9 * Math.sin(i * 0.004),
    pitch: 0.15 * Math.sin(i * 0.01) - 0.05,
    boost: Math.floor(i / 240) % 3 === 1,
    attack: i % 300 < 5,
    pulse: i % 500 >= 100 && i % 500 < 260,
    burst: i === 900,
  };
  world.step(cmd);
  for (const e of world.events) {
    eventCount++;
    if (e.type === 'hit') hits++;
    else if (e.type === 'playerDamage') playerDamage += e.damage;
  }
  world.events.length = 0;

  if ((i + 1) % every !== 0 && i !== ticks - 1) continue;
  const p = world.player;
  const bots = world.targets.map((b) => `[${num(b.pos.x)},${num(b.pos.y)},${num(b.pos.z)},${num(b.health)},${b.alive ? 1 : 0},${b.prey},${b.lives}]`);
  let active = 0;
  for (const pr of world.projectiles) if (pr.active) active++;
  line([
    ['tick', String(world.tick)],
    ['p', `[${num(p.origin.x)},${num(p.origin.y)},${num(p.origin.z)},${num(p.velocity.x)},${num(p.velocity.y)},${num(p.velocity.z)}]`],
    ['energy', num(p.energy)],
    ['health', num(p.health)],
    ['maxHealth', num(p.maxHealth)],
    ['ground', p.onGround ? '1' : '0'],
    ['up', p.alive && !p.down ? '1' : '0'],
    ['heat', num(p.heat)],
    ['lives', String(p.lives)],
    ['zone', num(world.zone.radius)],
    ['bots', '[' + bots.join(',') + ']'],
    ['shots', String(active)],
    ['events', String(eventCount)],
    ['hits', String(hits)],
    ['hurt', String(playerDamage)],
    ['over', world.over ? '1' : '0'],
  ]);
}
void TICK_DT;
