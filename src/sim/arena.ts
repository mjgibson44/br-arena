// Arena movement: running over floors, ramps and the tops of blocks, with
// the booster (Space, as in the pit) for getting up onto things, and the
// burst (Shift, as in the pit) for a shove.
//
// It is the movement of a built level rather than a bowl of sand. There is
// no skiing: your own legs are what get you going, up to a brisk run almost
// at once, and from there faster and faster for as long as you keep running.
// Turning hard, or stopping, gives that back. In the air you steer and
// strafe as in the pit, and the booster lifts you as it does there.
//
// The body is the same point under an orb as in the pit; against the blocks
// it is a box round the orb (see PLAYER_BOX), slid along whatever it meets,
// as in Quake: it is moved as far as it can go, the part of its velocity
// going into what stopped it is taken away, and it carries on with the rest.

import { Trace } from './collision';
import { ENERGY_MAX, MIN_WALK_NORMAL } from './constants';
import type { GlideBody, GlideEnv, GlideInput } from './glide';
import { PLAYER_BOX } from './solids';
import type { SurfaceSample } from './terrain';
import { type Vec3, vec3 } from './vec';

const tr = new Trace();
const from = vec3();
const to = vec3();
const surf: SurfaceSample = { y: 0, nx: 0, ny: 1, nz: 0 };

/** Below this speed, friction brings a body on the ground to a dead stop. */
const STOP_SPEED = 3;
/** Going up faster than this, a body is leaving the ground, not following it. */
const LEAVING = 4;
/** Soft boundary, as in the pit. */
const BOUNDS_SPRING = 1.4;
const BOUNDS_MAX_PUSH = 70;
const BOUNDS_HARD_MARGIN = 20;
/** The booster gives out over the last this many metres under the map's ceiling... */
const CEILING_FADE = 12;
/** ...and nobody goes more than this far above it (Foundry's walls stand higher, so nobody is thrown out over them). */
const CEILING_MARGIN = 3;

/** Height of whatever is underfoot at (x, z), at or below `y`: the ground, or the top of a block. */
export function floorHeight(env: GlideEnv, x: number, z: number, y = Infinity): number {
  const g = env.terrain.height(x, z);
  if (!env.solids) return g;
  const f = env.solids.floorAt(x, z, y);
  return f > g ? f : g;
}

/** Add speed along a unit direction, up to `wishspeed` measured along it. */
function push(v: Vec3, dx: number, dy: number, dz: number, wishspeed: number, accel: number, dt: number): void {
  const add = wishspeed - (v.x * dx + v.y * dy + v.z * dz);
  if (add <= 0) return;
  let a = accel * dt;
  if (a > add) a = add;
  v.x += dx * a;
  v.y += dy * a;
  v.z += dz * a;
}

function capHorizontal(v: Vec3, limit: number): void {
  const h = Math.hypot(v.x, v.z);
  if (h > limit && h > 1e-9) {
    const k = limit / h;
    v.x *= k;
    v.z *= k;
  }
}

/** Take out whatever part of `v` goes into a surface with normal n. */
function clip(v: Vec3, nx: number, ny: number, nz: number): number {
  const vn = v.x * nx + v.y * ny + v.z * nz;
  if (vn < 0) {
    v.x -= nx * vn;
    v.y -= ny * vn;
    v.z -= nz * vn;
  }
  return vn;
}

/** Advance one body by one tick of arena movement. (`cmd.ski` means nothing here.) */
export function arenaMove(b: GlideBody, cmd: GlideInput, dt: number, env: GlideEnv): void {
  const T = env.tuning;
  const A = env.arena!;
  const o = b.origin;
  const v = b.velocity;

  // Horizontal steering direction from the view yaw and movement keys.
  const sy = Math.sin(cmd.yaw);
  const cy = Math.cos(cmd.yaw);
  let wx = -sy * cmd.forward + cy * cmd.right;
  let wz = -cy * cmd.forward - sy * cmd.right;
  const wl = Math.hypot(wx, wz);
  let wish = Math.hypot(cmd.forward, cmd.right);
  if (wish > 1) wish = 1;
  if (wl > 1e-6) {
    wx /= wl;
    wz /= wl;
  } else {
    wish = 0;
  }

  // Past the edge of the play area, only steering along it or back in counts.
  const r = Math.hypot(o.x, o.z);
  b.outOfBounds = r > env.playRadius;
  let ux = 0;
  let uz = 0;
  if (b.outOfBounds) {
    ux = o.x / r;
    uz = o.z / r;
    const out = wx * ux + wz * uz;
    if (out > 0 && wish > 0) {
      wx -= ux * out;
      wz -= uz * out;
      const l = Math.hypot(wx, wz);
      if (l > 1e-6) {
        wish *= l;
        wx /= l;
        wz /= l;
      } else {
        wish = 0;
      }
    }
  }

  // --- booster and its tank, exactly as in the pit ---
  const boosting = cmd.boost && b.energy > (b.boosting ? 0 : T.boostMinEnergy);
  if (boosting) {
    b.energy -= T.boostDrain * dt;
    if (b.energy < 0) b.energy = 0;
    b.energyDelay = T.energyRegenDelay;
  } else if (cmd.boost) {
    // Held on an empty tank: nothing comes back until it is let go.
  } else if (b.energyDelay > 0) {
    b.energyDelay -= dt;
  } else if (b.energy < ENERGY_MAX) {
    b.energy += T.energyRegen * dt;
    if (b.energy > ENERGY_MAX) b.energy = ENERGY_MAX;
  }
  b.boosting = boosting;
  b.skiing = false;

  const wasGround = b.onGround;
  const jolted = b.jolted;
  b.jolted = false;
  // Thrown upwards by a blast: off the ground, whatever the legs are doing.
  const thrown = jolted && v.y > LEAVING;

  // --- booster lift: full close to the floor, fading with height and under the roof ---
  let lift = 0;
  if (boosting) {
    const headroom = (env.ceiling - o.y) / CEILING_FADE;
    const high = T.boostHigh * T.gravity;
    lift = T.boostUp;
    if (lift > high) {
      const up = (o.y - floorHeight(env, o.x, o.z, o.y + 0.5) - T.boostNear) / (T.boostFar - T.boostNear);
      if (up > 0) lift = up >= 1 ? high : lift + (high - lift) * up;
    }
    lift *= headroom >= 1 ? 1 : headroom > 0 ? headroom : 0;
  }

  const lifting = lift > T.gravity;
  const grounded = wasGround && !thrown && !lifting;

  if (grounded) {
    // Keep to the ground: whatever was going into it or away from it goes.
    const n = b.groundNormal;
    const vn = v.x * n.x + v.y * n.y + v.z * n.z;
    v.x -= n.x * vn;
    v.y -= n.y * vn;
    v.z -= n.z * vn;
    if (wish > 0) {
      // Steering direction laid onto the ground.
      const d = wx * n.x + wz * n.z;
      let tx = wx - n.x * d;
      let ty = -n.y * d;
      let tz = wz - n.z * d;
      const tl = Math.hypot(tx, ty, tz) || 1;
      tx /= tl;
      ty /= tl;
      tz /= tl;
      let along = v.x * tx + v.y * ty + v.z * tz;
      // Sideways sliding dies away: grip, which is what a hard turn costs.
      const k = Math.exp(-A.grip * dt);
      const lx = (v.x - tx * along) * k;
      const ly = (v.y - ty * along) * k;
      const lz = (v.z - tz * along) * k;
      // Up to a run at once; from there faster for as long as you keep going.
      const run = A.runSpeed * wish;
      const top = A.topSpeed * wish;
      // (A hair short of a run is a run: it never comes out exact, and would otherwise never build.)
      if (along < run - 0.01) along = Math.min(run, along + A.runAccel * dt);
      else if (along < top) along = Math.min(top, Math.max(along, run) + A.buildAccel * dt);
      else along = Math.max(top, along - A.overDecay * dt);
      v.x = tx * along + lx;
      v.y = ty * along + ly;
      v.z = tz * along + lz;
    } else {
      // Let go: friction, which soon stops you.
      const speed = Math.hypot(v.x, v.y, v.z);
      if (speed > 0) {
        const control = speed < STOP_SPEED ? STOP_SPEED : speed;
        let k = speed - control * T.groundFriction * dt;
        if (k < 0) k = 0;
        k /= speed;
        v.x *= k;
        v.y *= k;
        v.z *= k;
      }
    }
  } else if (wish > 0) {
    if (!boosting) {
      // Steering in the air turns you and can slow you, but adds nothing to speed you already have.
      const before = Math.hypot(v.x, v.z);
      const a = T.airAccel * wish * dt;
      v.x += wx * a;
      v.z += wz * a;
      capHorizontal(v, Math.max(before, T.airPushSpeed));
    }
    // Air strafing, as in Quake (and as in the pit).
    push(v, wx, 0, wz, T.airStrafeSpeed * wish, T.airStrafeAccel, dt);
  }

  // --- accelerations ---
  let ax = 0;
  let ay = grounded ? 0 : -T.gravity;
  let az = 0;
  if (boosting) {
    ay += lift;
    if (wish > 0) {
      // Sideways thrust turns and brakes, and gets you going, but never past the speed you had.
      const lat = T.boostLateral * wish * dt;
      let nx = v.x + wx * lat;
      let nz = v.z + wz * lat;
      const limit = Math.max(Math.hypot(v.x, v.z), T.boostLateralMaxSpeed);
      const h = Math.hypot(nx, nz);
      if (h > limit) {
        nx *= limit / h;
        nz *= limit / h;
      }
      ax += (nx - v.x) / dt;
      az += (nz - v.z) / dt;
    }
  }
  const speed = Math.hypot(v.x, v.y, v.z);
  if (speed > 1e-6) {
    const d = T.drag * speed;
    ax -= v.x * d;
    ay -= v.y * d;
    az -= v.z * d;
  }
  if (b.outOfBounds) {
    let p = (r - env.playRadius) * BOUNDS_SPRING;
    if (p > BOUNDS_MAX_PUSH) p = BOUNDS_MAX_PUSH;
    ax -= ux * p;
    az -= uz * p;
  }
  v.x += ax * dt;
  v.y += ay * dt;
  v.z += az * dt;

  // --- the move itself, slid along whatever is in the way ---
  const fall = -v.y;
  let floor = false;
  let fnx = 0;
  let fny = 1;
  let fnz = 0;
  const solids = env.solids;
  if (solids) {
    let left = dt;
    for (let i = 0; i < 4 && left > 0; i++) {
      from.x = o.x;
      from.y = o.y;
      from.z = o.z;
      to.x = o.x + v.x * left;
      to.y = o.y + v.y * left;
      to.z = o.z + v.z * left;
      solids.trace(tr, from, to, PLAYER_BOX);
      o.x = tr.endpos.x;
      o.y = tr.endpos.y;
      o.z = tr.endpos.z;
      if (tr.fraction >= 1) break;
      left *= 1 - tr.fraction;
      const nx = tr.normal.x;
      const ny = tr.normal.y;
      const nz = tr.normal.z;
      if (ny < MIN_WALK_NORMAL && ny > -0.3 && grounded && stepUp(env, o, v, left, A.stepUp)) {
        left = 0;
        floor = true;
        break;
      }
      clip(v, nx, ny, nz);
      if (ny >= MIN_WALK_NORMAL) {
        floor = true;
        fnx = nx;
        fny = ny;
        fnz = nz;
      }
    }
  } else {
    o.x += v.x * dt;
    o.y += v.y * dt;
    o.z += v.z * dt;
  }

  // The roof, and a hard stop a little beyond the soft wall.
  const roof = env.ceiling + CEILING_MARGIN;
  if (o.y > roof) {
    o.y = roof;
    if (v.y > 0) v.y = 0;
  }
  const hard = env.playRadius + BOUNDS_HARD_MARGIN;
  const pr = Math.hypot(o.x, o.z);
  if (pr > hard) {
    const nx = o.x / pr;
    const nz = o.z / pr;
    o.x = nx * hard;
    o.z = nz * hard;
    const outward = v.x * nx + v.z * nz;
    if (outward > 0) {
      v.x -= nx * outward;
      v.z -= nz * outward;
    }
  }

  // --- the ground under it all ---
  env.terrain.sample(o.x, o.z, surf);
  if (o.y <= surf.y) {
    o.y = surf.y;
    clip(v, surf.nx, surf.ny, surf.nz);
    if (surf.ny >= MIN_WALK_NORMAL) {
      floor = true;
      fnx = surf.nx;
      fny = surf.ny;
      fnz = surf.nz;
    }
  }

  if (!floor) {
    // Feel for a floor just underfoot: a little way when landing or standing,
    // further when running along it, so that it keeps hold over a dip or
    // down a ramp. Nothing, when on the way up.
    const rising = v.y > 0.5 && (lifting || thrown || !wasGround);
    const reach = rising ? 0 : wasGround && v.y < LEAVING ? A.snapDown : 0.05;
    if (reach > 0) {
      let best = -Infinity;
      if (surf.ny >= MIN_WALK_NORMAL && o.y - surf.y <= reach) {
        best = surf.y;
        fnx = surf.nx;
        fny = surf.ny;
        fnz = surf.nz;
      }
      if (solids) {
        from.x = o.x;
        from.y = o.y;
        from.z = o.z;
        to.x = o.x;
        to.y = o.y - reach;
        to.z = o.z;
        solids.trace(tr, from, to, PLAYER_BOX);
        if (tr.fraction < 1 && tr.normal.y >= MIN_WALK_NORMAL && tr.endpos.y > best) {
          best = tr.endpos.y;
          fnx = tr.normal.x;
          fny = tr.normal.y;
          fnz = tr.normal.z;
        }
      }
      if (best > -Infinity) {
        o.y = best;
        floor = true;
        clip(v, fnx, fny, fnz);
      }
    }
  }

  if (floor && !wasGround && env.emit && fall > 2) env.emit({ type: 'land', speed: fall });
  b.onGround = floor;
  b.groundNormal.x = fnx;
  b.groundNormal.y = fny;
  b.groundNormal.z = fnz;
}

/**
 * Walking into something no higher than a step: up over it instead. Tries
 * the rest of the move from a step higher, and keeps it if that ends on a
 * floor further along than the wall allowed.
 */
function stepUp(env: GlideEnv, o: Vec3, v: Vec3, left: number, step: number): boolean {
  const solids = env.solids!;
  const sx = o.x;
  const sy = o.y;
  const sz = o.z;
  from.x = sx;
  from.y = sy;
  from.z = sz;
  to.x = sx;
  to.y = sy + step;
  to.z = sz;
  solids.trace(tr, from, to, PLAYER_BOX);
  if (tr.fraction < 1) return false;
  from.y = sy + step;
  to.x = sx + v.x * left;
  to.y = sy + step;
  to.z = sz + v.z * left;
  solids.trace(tr, from, to, PLAYER_BOX);
  const ax = tr.endpos.x;
  const az = tr.endpos.z;
  if (Math.hypot(ax - sx, az - sz) < 0.02) return false;
  from.x = ax;
  from.z = az;
  to.x = ax;
  to.y = sy - 0.05;
  to.z = az;
  solids.trace(tr, from, to, PLAYER_BOX);
  if (tr.fraction >= 1 || tr.normal.y < MIN_WALK_NORMAL) return false;
  o.x = tr.endpos.x;
  o.y = tr.endpos.y;
  o.z = tr.endpos.z;
  return true;
}

/**
 * Put a body down on whatever is under (x, z), at rest: the ground, or the
 * top of a block. If there is no room to stand there (it would be up
 * against a wall, or half in one), the nearest place close by that there is.
 */
export function placeOnFloor(b: GlideBody, env: GlideEnv, x: number, z: number, y = Infinity): void {
  let h = floorHeight(env, x, z, y);
  const solids = env.solids;
  if (solids && solids.overlaps(x, h + 0.05, z, PLAYER_BOX)) {
    search: for (let r = 1.5; r <= 15; r += 1.5) {
      const n = Math.max(8, Math.round(r * 3));
      for (let i = 0; i < n; i++) {
        const a = (i / n) * Math.PI * 2;
        const tx = x + Math.cos(a) * r;
        const tz = z + Math.sin(a) * r;
        const th = floorHeight(env, tx, tz, y);
        if (Math.abs(th - h) < 1.5 && !solids.overlaps(tx, th + 0.05, tz, PLAYER_BOX)) {
          x = tx;
          z = tz;
          h = th;
          break search;
        }
      }
    }
  }
  b.origin.x = x;
  b.origin.y = h;
  b.origin.z = z;
  b.velocity.x = 0;
  b.velocity.y = 0;
  b.velocity.z = 0;
  b.onGround = true;
  b.groundNormal.x = 0;
  b.groundNormal.y = 1;
  b.groundNormal.z = 0;
  b.boosting = false;
  b.skiing = false;
  b.outOfBounds = false;
  b.jolted = false;
}
