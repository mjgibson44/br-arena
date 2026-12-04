// Glide movement: skiing and boosting over terrain.
//
// On the ground there is no friction while skiing: the slope does the accelerating, and speed you
// build on the way down carries you up the next rise. The booster burns a limited energy tank to
// push you upwards (and a little sideways), which is how you crest hills without paying back all
// your speed.
//
// A body is a point riding the terrain surface; the visible orb and the eye float a fixed height
// above it. Each tick takes the ballistic step the body would make in free flight and then asks one
// question: did that end up under the ground? If so the body is in contact and its velocity is
// turned along the surface; if not it is airborne. Leaving the ground over a crest and sticking
// through a dip both fall out of that single test.

import Foundation

/// The parts of a player (or a bot) that glide movement reads and writes.
class GlideBody {
    /// Contact point: on the surface when grounded.
    var origin = Vec3()
    var velocity = Vec3()
    var onGround = false
    var groundNormal = Vec3(0, 1, 0)
    var energy = ENERGY_MAX
    var energyDelay = 0.0
    var boosting = false
    var skiing = false
    var outOfBounds = false
    /// Set by anything outside this file that changes the velocity (an explosion, say). The next tick
    /// then treats what the ground takes out of it as an impact rather than as the surface turning a slide.
    var jolted = false
}

struct GlideInput {
    var forward = 0.0
    var right = 0.0
    var yaw = 0.0
    var ski = false
    var boost = false
}

final class GlideEnv {
    let terrain: Heightfield
    var tuning: GlideTuning
    /// The play area is a disc of this radius about the origin, with a soft wall.
    let playRadius: Double
    /// Boosters fade out over the last stretch below this height.
    let ceiling: Double

    init(terrain: Heightfield, tuning: GlideTuning, playRadius: Double, ceiling: Double) {
        self.terrain = terrain
        self.tuning = tuning
        self.playRadius = playRadius
        self.ceiling = ceiling
    }
}

/// Below this speed, friction brings a walking body to a dead stop.
private let STOP_SPEED = 3.0
/// Soft boundary: push per metre past the edge, and its ceiling (m/s^2).
private let BOUNDS_SPRING = 1.4
private let BOUNDS_MAX_PUSH = 70.0
/// Fraction of outward speed removed per second while out of bounds.
private let BOUNDS_DAMPING = 2.5
/// Nothing gets further than this past the edge, whatever it does.
private let BOUNDS_HARD_MARGIN = 60.0
/// Booster lift fades to nothing over this many metres below the ceiling.
private let CEILING_FADE = 80.0
/// How far momentum can carry a body above the ceiling.
private let CEILING_MARGIN = 100.0
/// In continuous contact the surface turns the velocity without taking speed. Past this ratio of
/// into-surface to along-surface speed in a single tick the turn is too sharp to count as sliding
/// and is treated as an impact instead.
private let MAX_REDIRECT_RATIO = 0.35

/// Add speed along a unit direction, up to `wishspeed` measured along it.
@inline(__always)
private func push(_ v: inout Vec3, _ dx: Double, _ dy: Double, _ dz: Double, _ wishspeed: Double, _ accel: Double, _ dt: Double) {
    let add = wishspeed - (v.x * dx + v.y * dy + v.z * dz)
    if add <= 0 { return }
    var a = accel * dt
    if a > add { a = add }
    v.x += dx * a
    v.y += dy * a
    v.z += dz * a
}

/// Put a body on the ground at (x, z), at rest.
func placeOnTerrain(_ b: GlideBody, _ terrain: Heightfield, _ x: Double, _ z: Double) {
    let s = terrain.sample(x, z)
    b.origin = Vec3(x, s.y, z)
    b.velocity = Vec3()
    b.onGround = true
    b.groundNormal = Vec3(s.nx, s.ny, s.nz)
    b.boosting = false
    b.skiing = false
    b.outOfBounds = false
    b.jolted = false
}

/// Advance one body by one tick. Returns the speed it came down at if it touched down this tick,
/// and a negative number otherwise.
@discardableResult
func glideMove(_ b: GlideBody, _ cmd: GlideInput, _ dt: Double, _ env: GlideEnv) -> Double {
    let T = env.tuning
    let o = b.origin
    var v = b.velocity

    // Horizontal steering direction from the view yaw and movement keys.
    let sy = sin(cmd.yaw)
    let cy = cos(cmd.yaw)
    var wx = -sy * cmd.forward + cy * cmd.right
    var wz = -cy * cmd.forward - sy * cmd.right
    let wl = hyp(wx, wz)
    var wish = hyp(cmd.forward, cmd.right)
    if wish > 1 { wish = 1 }
    if wl > 1e-6 {
        wx /= wl
        wz /= wl
    } else {
        wish = 0
    }

    // Past the edge of the play area nothing you do can take you further out: only the part of your
    // steering that points along the edge or back in counts.
    let r = hyp(o.x, o.z)
    let outOfBounds = r > env.playRadius
    b.outOfBounds = outOfBounds
    var ux = 0.0
    var uz = 0.0
    if outOfBounds {
        ux = o.x / r
        uz = o.z / r
        let out = wx * ux + wz * uz
        if out > 0 && wish > 0 {
            wx -= ux * out
            wz -= uz * out
            let l = hyp(wx, wz)
            if l > 1e-6 {
                wish *= l
                wx /= l
                wz /= l
            } else {
                wish = 0
            }
        }
    }

    // --- booster and its energy tank ---
    let boosting = cmd.boost && b.energy > (b.boosting ? 0 : T.boostMinEnergy)
    if boosting {
        b.energy -= T.boostDrain * dt
        if b.energy < 0 { b.energy = 0 }
        b.energyDelay = T.energyRegenDelay
    } else if cmd.boost {
        // Key held on an empty tank: nothing comes back until you let go, so the booster can't
        // sputter on and off as it refills.
    } else if b.energyDelay > 0 {
        b.energyDelay -= dt
    } else if b.energy < ENERGY_MAX {
        b.energy += T.energyRegen * dt
        if b.energy > ENERGY_MAX { b.energy = ENERGY_MAX }
    }
    b.boosting = boosting

    // --- forces that act through the ground: friction, walking, ski steering ---
    let wasGround = b.onGround
    let jolted = b.jolted
    b.jolted = false
    var skiing = false
    /// Hover-walking on ground you can stand on: the hover holds you against the slope.
    var holding = false
    let gn = b.groundNormal
    if wasGround {
        // Steering direction laid onto the slope.
        var tx = 0.0
        var ty = 0.0
        var tz = 0.0
        if wish > 0 {
            let d = wx * gn.x + wz * gn.z
            tx = wx - gn.x * d
            ty = -gn.y * d
            tz = wz - gn.z * d
            var tl = hyp(tx, ty, tz)
            if tl == 0 { tl = 1 }
            tx /= tl
            ty /= tl
            tz /= tl
        }
        if cmd.ski {
            // Skiing: no friction at all.
            skiing = true
            if wish > 0 {
                let sp = hyp(v.x, v.y, v.z)
                if sp > 0.5 {
                    let vx = v.x / sp
                    let vy = v.y / sp
                    let vz = v.z / sp
                    // How much of the steering direction lies along our travel, and across it.
                    let along = tx * vx + ty * vy + tz * vz
                    let lx = tx - vx * along
                    let ly = ty - vy * along
                    let lz = tz - vz * along
                    let across = hyp(lx, ly, lz)
                    if across > 1e-4 {
                        // Carve: swing the velocity towards where we are steering without changing
                        // its size, like an edge biting. The faster you go, the wider the arc.
                        var turn = (T.skiTurn * across * wish * dt) / max(sp, T.skiPushSpeed)
                        let want = atan2(across, along)
                        if turn > want { turn = want }
                        let c = cos(turn)
                        let k = (sin(turn) * sp) / across
                        v.x = v.x * c + lx * k
                        v.y = v.y * c + ly * k
                        v.z = v.z * c + lz * k
                    }
                    if along < -0.2 {
                        // Steering against the direction of travel: scrub speed.
                        var k = 1 - (T.skiBrake * -along * wish * dt) / sp
                        if k < 0 { k = 0 }
                        v.x *= k
                        v.y *= k
                        v.z *= k
                    }
                }
                // A push to get you moving: brisk on the flat or downhill, but fading to almost
                // nothing against a slope, so climbing takes momentum or the booster. It stops
                // helping once you are up to speed, so weaving is never a way to manufacture momentum.
                if sp < T.skiPushSpeed {
                    let uphill = ty < 0.02 ? 0 : ty > 0.14 ? 1 : (ty - 0.02) / 0.12
                    let accel = T.skiStartAccel + (T.skiAccel - T.skiStartAccel) * uphill * uphill * (3 - 2 * uphill)
                    push(&v, tx, ty, tz, T.skiPushSpeed * wish, accel, dt)
                }
            }
        } else if gn.y >= MIN_WALK_NORMAL {
            // Hover-walking: friction, which is also what stops you when you let go of ski.
            holding = true
            let speed = hyp(v.x, v.y, v.z)
            if speed > 0 {
                let control = speed < STOP_SPEED ? STOP_SPEED : speed
                var k = speed - control * T.groundFriction * dt
                if k < 0 { k = 0 }
                k /= speed
                v.x *= k
                v.y *= k
                v.z *= k
            }
            if wish > 0 { push(&v, tx, ty, tz, T.runSpeed * wish, T.groundAccel, dt) }
        } else if wish > 0 {
            // Too steep to stand on: you slide, with only a little say in where.
            let before = hyp(v.x, v.y, v.z)
            push(&v, tx, ty, tz, T.airPushSpeed * wish, T.airAccel, dt)
            let after = hyp(v.x, v.y, v.z)
            let limit = max(before, T.airPushSpeed)
            if after > limit {
                let k = limit / after
                v.x *= k
                v.y *= k
                v.z *= k
            }
        }
    } else if wish > 0 {
        if !boosting {
            // Steering in the air turns you a little and can slow you, and gets you moving from a
            // standstill, without adding to speed you already have.
            let before = hyp(v.x, v.z)
            let a = T.airAccel * wish * dt
            v.x += wx * a
            v.z += wz * a
            let limit = max(before, T.airPushSpeed)
            let h = hyp(v.x, v.z)
            if h > limit && h > 1e-9 {
                let k = limit / h
                v.x *= k
                v.z *= k
            }
        }
        // Air strafing, as in Quake. You are pushed towards where you are steering whenever you have
        // next to no speed that way: nothing happens steering along your travel, but steer across it
        // while turning the view the same way and the push keeps landing, so your path bends round
        // with the view, and picks up a little speed as it goes.
        push(&v, wx, 0, wz, T.airStrafeSpeed * wish, T.airStrafeAccel, dt)
    }
    b.skiing = skiing

    // --- accelerations for the ballistic step ---
    var ax = 0.0
    var ay = -T.gravity
    var az = 0.0
    // A change of velocity that is not also a change of path this tick.
    var hx = 0.0
    var hy = 0.0
    var hz = 0.0
    if holding {
        // The hover cancels the part of gravity that pulls along the slope, so standing still on a
        // hillside means staying put. Skiing is what lets gravity in.
        let g = T.gravity
        hx = -g * gn.y * gn.x
        hy = g * (1 - gn.y * gn.y)
        hz = -g * gn.y * gn.z
    }
    if boosting {
        // Lift, fading out below the roof of the arena.
        let headroom = (env.ceiling - o.y) / CEILING_FADE
        // Full lift close to the ground, where it carries you up a slope; less and less the higher
        // above it you are, until it cannot hold you up.
        let high = T.boostHigh * T.gravity
        var lift = T.boostUp
        if lift > high {
            let up = (o.y - env.terrain.height(o.x, o.z) - T.boostNear) / (T.boostFar - T.boostNear)
            if up > 0 { lift = up >= 1 ? high : lift + (high - lift) * up }
        }
        ay += lift * (headroom >= 1 ? 1 : headroom > 0 ? headroom : 0)
        if wish > 0 {
            // Sideways thrust turns you and brakes you at any speed, and gets you moving when you
            // are slow, but never takes you past the speed you already had: the booster is not an engine.
            let lat = T.boostLateral * wish * dt
            var nx = v.x + wx * lat
            var nz = v.z + wz * lat
            let limit = max(hyp(v.x, v.z), T.boostLateralMaxSpeed)
            let h = hyp(nx, nz)
            if h > limit {
                nx *= limit / h
                nz *= limit / h
            }
            ax += (nx - v.x) / dt
            az += (nz - v.z) / dt
        }
    }
    let speed = hyp(v.x, v.y, v.z)
    if speed > 1e-6 {
        let d = T.drag * speed
        ax -= v.x * d
        ay -= v.y * d
        az -= v.z * d
    }

    // Soft wall around the play area.
    if outOfBounds {
        var p = (r - env.playRadius) * BOUNDS_SPRING
        if p > BOUNDS_MAX_PUSH { p = BOUNDS_MAX_PUSH }
        ax -= ux * p
        az -= uz * p
        let outward = v.x * ux + v.z * uz
        if outward > 0 {
            var k = BOUNDS_DAMPING * dt
            if k > 1 { k = 1 }
            v.x -= ux * outward * k
            v.z -= uz * outward * k
        }
    }

    // --- the ballistic step (exact for constant acceleration) ---
    let half = 0.5 * dt * dt
    var px = o.x + v.x * dt + ax * half
    var py = o.y + v.y * dt + ay * half
    var pz = o.z + v.z * dt + az * half
    ax += hx
    ay += hy
    az += hz
    v.x += ax * dt
    v.y += ay * dt
    v.z += az * dt

    // The roof: momentum can carry you a little past where the booster gives out, and no further.
    let roof = env.ceiling + CEILING_MARGIN
    if py > roof {
        py = roof
        if v.y > 0 { v.y = 0 }
    }

    // ...and a hard stop a little way beyond the soft wall, for anything it could not turn.
    let hard = env.playRadius + BOUNDS_HARD_MARGIN
    let pr = hyp(px, pz)
    if pr > hard {
        let nx = px / pr
        let nz = pz / pr
        px = nx * hard
        pz = nz * hard
        let outward = v.x * nx + v.z * nz
        if outward > 0 {
            v.x -= nx * outward
            v.z -= nz * outward
        }
    }

    let surf = env.terrain.sample(px, pz)
    if py > surf.y {
        // Clear of the ground.
        b.origin = Vec3(px, py, pz)
        b.velocity = v
        b.onGround = false
        return -1
    }

    // In contact: sit on the surface and take out the velocity going into it.
    var landed = -1.0
    let nx = surf.nx
    let ny = surf.ny
    let nz = surf.nz
    let vn = v.x * nx + v.y * ny + v.z * nz
    if vn < 0 {
        v.x -= nx * vn
        v.y -= ny * vn
        v.z -= nz * vn
        if wasGround && !jolted {
            // Sliding. Part of `vn` is just this tick's gravity pressing into the slope, which the
            // ground rightly cancels. The rest is there because the surface curved under us since
            // the last tick (up into our path in a dip, away from it over a rise). A frictionless
            // surface turns that momentum; it does not absorb it. So give that part back as speed.
            let turned = vn - (ax * nx + ay * ny + az * nz) * dt
            let along2 = v.x * v.x + v.y * v.y + v.z * v.z
            if along2 > 1e-8 && turned * turned < MAX_REDIRECT_RATIO * MAX_REDIRECT_RATIO * along2 {
                let k = (1 + (turned * turned) / along2).squareRoot()
                v.x *= k
                v.y *= k
                v.z *= k
            }
        } else if !wasGround {
            // Touchdown: whatever was aimed into the ground is gone. Landing on a slope that matches
            // your path is how you keep your speed.
            landed = -vn
        }
    }
    b.origin = Vec3(px, surf.y, pz)
    b.velocity = v
    b.onGround = true
    b.groundNormal = Vec3(nx, ny, nz)
    return landed
}

// MARK: The edge of the world (battle royale)

/// Further out than anything that can be seen: at the start, nothing has fallen.
let ZONE_START = 4500.0
/// Seconds before anything happens, then seconds for the desert outside the bowl to go...
let ZONE_GRACE = 8.0
let ZONE_SWEEP = 14.0
/// ...up to the rim, from where the edge closes to nothing in this long (unless the map says otherwise).
let ZONE_RIM = 900.0
let ZONE_CLOSE = 360.0

/// The ground ends at a circle about the centre of the map, and the circle never stops closing.
struct Zone {
    /// Distance from the centre at which the ground now ends.
    var radius = ZONE_START
    /// Seconds the match has run, by the zone's own clock.
    var elapsed = 0.0
    /// The edge has started to move.
    var moving = false
    /// How much of the bowl has gone: 0 until the edge reaches the rim, 1 when nothing is left.
    var progress = 0.0
    /// There is no ground left.
    var done = false
    /// Where the steady closing starts from, and how long it takes.
    var rim = ZONE_RIM
    var close = ZONE_CLOSE
    /// 1 for a steady pace; more, and the edge comes in fast at first and slows.
    var curve = 1.0

    /// Advance the edge by `dt` seconds. Returns true on the tick it starts to move.
    mutating func advance(_ dt: Double) -> Bool {
        if done { return false }
        elapsed += dt
        let t = elapsed - ZONE_GRACE
        if t <= 0 { return false }
        let began = !moving
        moving = true
        if t < ZONE_SWEEP {
            radius = ZONE_START + (rim - ZONE_START) * (t / ZONE_SWEEP)
        } else {
            progress = min(1, (t - ZONE_SWEEP) / close)
            radius = rim * pow(1 - progress, curve)
            if progress >= 1 { done = true }
        }
        return began
    }
}
