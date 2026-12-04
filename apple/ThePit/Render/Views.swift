// What the things in the world look like: the bots, the shots, what falls from the sky, and the
// dust in the air. Each of these turns the simulation's state into sprites and lights every frame;
// none of them owns anything on the GPU.

import Foundation
import simd

/// What a displayed colour is as light, and back again.
func linearToSrgb(_ c: Double) -> Double {
    c < 0.0031308 ? c * 12.92 : 1.055 * pow(c, 0.41666) - 0.055
}

private func smooth(_ t: Double) -> Double {
    let c = t < 0 ? 0 : t > 1 ? 1 : t
    return c * c * (3 - 2 * c)
}

// MARK: - Bots

/// Bots are orbs of light: a solid polygon for a body, a coloured halo, and a pool of their own
/// light on the ground beneath them (which is also what tells you how high one is).
///
/// The glow round each says how much health it has: reaching far out when it has plenty, drawn in
/// close when it is nearly gone. There are no health bars.
final class BotViews {
    private struct View {
        var hex: UInt32
        /// The colour as plain display components, for the sprites...
        var r: Double
        var g: Double
        var b: Double
        /// ...and as light, for what is lit by it.
        var lr: Double
        var lg: Double
        var lb: Double
        /// 1 right after a hit, decaying to 0.
        var flash = 0.0
        var phase: Double
        /// Which polygon its body is (see SHAPE_NAMES).
        var shape: Int
    }

    private var views: [View] = []
    /// Pools of light to draw this frame.
    private(set) var pools: [PoolInstance] = []
    /// Distance over which haze dims far-off orbs.
    private let hazeDistance = 1500.0

    /// `looks` gives each bot (by id) its own colour and shape.
    init(world: World, looks: [Look]) {
        for t in world.bots {
            let look = t.id < looks.count ? looks[t.id] : Look(name: botName(t.id), hex: 0xff3d78, shape: 0)
            let c = look.color
            views.append(
                View(
                    hex: look.hex, r: c.r, g: c.g, b: c.b, lr: srgbToLinear(c.r), lg: srgbToLinear(c.g), lb: srgbToLinear(c.b), phase: Double(t.id) * 1.7,
                    shape: look.shape))
        }
    }

    func hex(of id: Int) -> UInt32 {
        id >= 0 && id < views.count ? views[id].hex : 0xffffff
    }

    /// A bot's colour as light.
    func light(of id: Int) -> (Double, Double, Double) {
        id >= 0 && id < views.count ? (views[id].lr, views[id].lg, views[id].lb) : (1, 1, 1)
    }

    func onHit(_ id: Int) {
        if id >= 0 && id < views.count { views[id].flash = 1 }
    }

    func update(world: World, alpha: Double, dt: Double, eye: Vec3, effects: Effects) {
        let time = world.time
        let glows = effects.additive
        pools.removeAll(keepingCapacity: true)

        for (i, t) in world.bots.enumerated() where i < views.count {
            if !t.alive {
                views[i].flash = 0
                continue
            }
            let x = t.prev.x + (t.pos.x - t.prev.x) * alpha
            let y = t.prev.y + (t.pos.y - t.prev.y) * alpha
            let z = t.prev.z + (t.pos.z - t.prev.z) * alpha

            // Swell into existence with a little overshoot.
            let age = (time - t.spawnTime) / 0.3
            var s = 1.0
            if age < 1 {
                let k = age - 1
                s = max(0.01, 1 + 2.2 * k * k * k + 1.2 * k * k)
            }
            if views[i].flash > 0 { views[i].flash = max(0, views[i].flash - dt * 8) }
            let v = views[i]
            let f = v.flash
            let breathe = 1 + sin(time * 3.1 + v.phase) * 0.05

            let dist = hyp(x - eye.x, y - eye.y, z - eye.z)
            // Far-off orbs dim into the haze but never shrink to nothing: they are what you navigate by.
            let haze = exp(-pow(dist / hazeDistance, 1.5))
            let R = t.radius * s
            // Health is the glow around the body: a soft light of its own colour that reaches a
            // long way out at full health (further still for a maximum raised past the usual) and
            // draws in as the health goes, until someone nearly gone is little more than the bare shape.
            let hp = max(0, t.health / PLAYER_MAX_HEALTH)
            let size = max(R * 2, dist * 0.006) * (1 + f * 0.15)
            glows.sprite(x, y, z, size * (1.3 + 2.2 * hp) * breathe, v.r, v.g, v.b, (0.08 + 0.1 * min(1, hp) + f * 0.3) * haze)
            glows.sprite(x, y, z, size * (1.15 + 1.1 * hp) * breathe * (1 + f * 0.5), v.r, v.g, v.b, 0.34 * haze)
            // The body itself is always at full strength: a solid shape the size of what a shot has
            // to hit, which flares white when one does. (A polygon is drawn a little over size, so
            // that it covers what a shot has to hit.)
            let br = v.r + (1 - v.r) * f
            let bg = v.g + (1 - v.g) * f
            let bb = v.b + (1 - v.b) * f
            effects.solid.poly(x, y, z, size * 1.22, br, bg, bb, min(1, 0.4 + haze), v.shape)

            // Double damage shows as a ring of gold standing off from the body, turning slowly brighter and dimmer.
            if t.damageUntil > time { glows.ring(x, y, z, size * 2.6, 1.0, 0.82, 0.25, (0.75 + 0.25 * sin(time * 9)) * haze) }

            // Pool of light on the sand underneath.
            let surf = world.terrain.sample(x, z)
            let height = y - surf.y - t.radius
            if height < 26 && surf.ny > 0.3 {
                let k = max(0, 1 - height / 26)
                let strength = (0.5 * k * k + f * 0.25) * haze
                if strength > 0.01 {
                    let size = t.radius * (5 + max(0, height) * 0.45) * s
                    // Additive, so dimming the colour is the same as lowering opacity.
                    pools.append(
                        PoolInstance(
                            posSize: SIMD4<Float>(Float(x + surf.nx * 0.12), Float(surf.y + surf.ny * 0.12), Float(z + surf.nz * 0.12), Float(size)),
                            normal: SIMD4<Float>(Float(surf.nx), Float(surf.ny), Float(surf.nz), 0),
                            color: SIMD4<Float>(Float(linearToSrgb(v.lr * strength)), Float(linearToSrgb(v.lg * strength)), Float(linearToSrgb(v.lb * strength)), 1)))
                }
            }
        }
    }
}

// MARK: - Shots

private struct ShotLook {
    var haloAlpha: Double
    /// Halo and core diameters in metres, and the smallest they may appear (as a fraction of distance).
    var haloSize: Double
    var haloMin: Double
    var coreSize: Double
    var coreMin: Double
    /// Radius of the light thrown on the ground.
    var lightRadius: Double
    /// Distance over which a shot of yours eases from where it seems to leave onto its true path.
    var blend: Double
    /// Wake: metres between motes.
    var wake: Double
}

private let SHOT_LOOKS: [ShotLook] = [
    ShotLook(haloAlpha: 0.85, haloSize: 3.0, haloMin: 0.014, coreSize: 1.15, coreMin: 0.006, lightRadius: 11, blend: 12, wake: 0.5),
    ShotLook(haloAlpha: 0.9, haloSize: 1.3, haloMin: 0.009, coreSize: 0.5, coreMin: 0.004, lightRadius: 3.5, blend: 16, wake: 0.9),
]

/// The most wake motes one shot may leave in one frame.
private let WAKE_PER_FRAME = 12.0

/// What projectiles look like. The simulation's projectiles always travel the exact line from the
/// eye through the crosshair; here the player's own are drawn starting low and to one side and
/// eased onto that true line over the first few metres, so shots look like they leave a weapon but
/// land on the crosshair.
///
/// Every shot is a ball of light in the colour of whoever fired it: a halo and a white-hot core, a
/// light on the sand beneath it, and a wake.
final class ProjectileViews {
    private struct View {
        var active = false
        var weapon = W_BLAST
        var halo = (1.0, 1.0, 1.0)
        var core = (1.0, 1.0, 1.0)
        var light = (1.0, 1.0, 1.0)
        var proj: Projectile?
        var projId = 0
        /// Visual offset from the true path at launch (world space).
        var offset = Vec3()
        /// Where the projectile started, to measure distance travelled.
        var start = Vec3()
        /// Last wake emission point.
        var trail = Vec3()
        var spin = 0.0
    }

    private var views: [View] = []

    /// Start drawing a newly fired projectile. For the player's own shots `from` is where the shot
    /// should seem to leave from, in world space; anyone else's start exactly where the simulation
    /// says (pass nil).
    func spawn(world: World, projId: Int, weapon: Int, from: Vec3?, color: (Double, Double, Double)) {
        // A point-blank shot can already have hit by the time we hear about it.
        guard let proj = world.projectiles.first(where: { $0.active && $0.id == projId }) else { return }
        let start = proj.prev
        var v = View()
        v.active = true
        v.weapon = weapon
        v.halo = color
        v.core = (color.0 * 0.25 + 0.75, color.1 * 0.25 + 0.75, color.2 * 0.25 + 0.75)
        v.light = (color.0 * 1.6, color.1 * 1.6, color.2 * 1.6)
        v.proj = proj
        v.projId = projId
        v.offset = from.map { $0 - start } ?? Vec3()
        v.start = start
        v.trail = start + v.offset
        if let i = views.firstIndex(where: { !$0.active }) {
            views[i] = v
        } else {
            views.append(v)
        }
    }

    /// Forget every shot being drawn (the world they belonged to is gone).
    func clear() {
        views.removeAll(keepingCapacity: true)
    }

    /// The projectile hit something or timed out.
    func end(_ projId: Int) {
        if let i = views.firstIndex(where: { $0.active && $0.projId == projId }) {
            views[i].active = false
            views[i].proj = nil
        }
    }

    /// Submit this frame's shots. Call before Effects.update().
    func update(alpha: Double, dt: Double, eye: Vec3, effects fx: Effects) {
        let glows = fx.additive
        for i in views.indices where views[i].active {
            guard let p = views[i].proj, p.active, p.id == views[i].projId else {
                views[i].active = false
                views[i].proj = nil
                continue
            }
            var v = views[i]
            let look = SHOT_LOOKS[v.weapon == W_PULSE ? 1 : 0]

            // True position this frame, eased over from where it appeared to leave.
            let x = p.prev.x + (p.pos.x - p.prev.x) * alpha
            let y = p.prev.y + (p.pos.y - p.prev.y) * alpha
            let z = p.prev.z + (p.pos.z - p.prev.z) * alpha
            let travelled = hyp(x - v.start.x, y - v.start.y, z - v.start.z)
            let k = 1 - smooth(travelled / look.blend)
            let vx = x + v.offset.x * k
            let vy = y + v.offset.y * k
            let vz = z + v.offset.z * k

            // The orb. Far-off shots keep a minimum size on screen, so you can follow them.
            let dist = hyp(vx - eye.x, vy - eye.y, vz - eye.z)
            var pulse = 1.0
            if v.weapon == W_BLAST {
                // A slow throb, so the heavy orb feels alive.
                v.spin += dt * 14
                pulse = 1 + sin(v.spin) * 0.08
            }
            glows.sprite(vx, vy, vz, max(look.haloSize, dist * look.haloMin) * pulse, v.halo.0, v.halo.1, v.halo.2, look.haloAlpha)
            glows.sprite(vx, vy, vz, max(look.coreSize, dist * look.coreMin) * pulse, v.core.0, v.core.1, v.core.2, 1)
            fx.frameLight(vx, vy, vz, v.light.0, v.light.1, v.light.2, look.lightRadius)

            // Wake: motes at even spacing along the path. A shot that outruns its allowance for
            // the frame drops the part of the wake furthest behind rather than letting it fall
            // further back every frame.
            let spacing = look.wake
            var dx = vx - v.trail.x
            var dy = vy - v.trail.y
            var dz = vz - v.trail.z
            var d = hyp(dx, dy, dz)
            let reach = spacing * WAKE_PER_FRAME
            if d > reach {
                let skip = (d - reach) / d
                v.trail.x += dx * skip
                v.trail.y += dy * skip
                v.trail.z += dz * skip
                dx = vx - v.trail.x
                dy = vy - v.trail.y
                dz = vz - v.trail.z
                d = reach
            }
            while d >= spacing {
                v.trail.x += (dx / d) * spacing
                v.trail.y += (dy / d) * spacing
                v.trail.z += (dz / d) * spacing
                if v.weapon == W_BLAST {
                    fx.blastTrail(v.trail.x, v.trail.y, v.trail.z, color: v.halo)
                } else {
                    fx.orbTrail(v.trail.x, v.trail.y, v.trail.z, color: v.halo)
                }
                dx = vx - v.trail.x
                dy = vy - v.trail.y
                dz = vz - v.trail.z
                d = hyp(dx, dy, dz)
            }
            views[i] = v
        }
    }
}

// MARK: - Pickups

/// What has fallen from the sky: an orb of its colour under a tall streak of light, to be seen from afar.
func drawPickups(world: World, alpha: Double, eye: Vec3, effects: Effects) {
    let glows = effects.additive
    for pk in world.pickups where pk.active {
        let x = pk.pos.x
        let y = pk.prev.y + (pk.pos.y - pk.prev.y) * alpha
        let z = pk.pos.z
        let gold = pk.kind == .damage
        let r = gold ? 1.0 : 0.3
        let g = gold ? 0.8 : 1.0
        let b = gold ? 0.2 : 0.45
        let dist = hyp(x - eye.x, y - eye.y, z - eye.z)
        let pulse = 1 + sin(world.time * 5 + Double(pk.id)) * 0.12
        glows.sprite(x, y, z, max(9, dist * 0.03) * pulse, r, g, b, 0.55)
        glows.disc(x, y, z, max(2.4, dist * 0.008), r, g, b, 1)
        glows.ring(x, y, z, max(5, dist * 0.016) * pulse, r, g, b, 0.9)
        // A pillar of light standing over it, to be found by from anywhere in the arena.
        let wide = max(5, dist * 0.014)
        for k in 1...26 { glows.sprite(x, y + Double(k) * 15, z, wide, r, g, b, 0.6 * (1 - Double(k) / 27)) }
        effects.frameLight(x, y, z, r * 0.8, g * 0.8, b * 0.8, 14)
    }
}

// MARK: - Dust

private let WIND = Vec3(2.4, 0.15, 1.3)

/// Motes of dust hanging in the air around the camera.
///
/// Smooth, untextured sand gives the eye nothing to judge speed by, so this puts a sparse field of
/// faint streaks in the air: still, they drift on the wind; at speed they stretch and rush past.
final class Dust {
    private var drift = Vec3()
    private(set) var state = DustState()

    /// `velocity` is the camera's own velocity; streaks trail opposite to it.
    func update(_ dt: Double, eye: Vec3, velocity: Vec3) {
        drift = Vec3.ma(drift, WIND, dt)
        // Where the camera is in the box of motes. (Worked out here, in full precision: the
        // shader's own arithmetic is too coarse this far from the origin.)
        func wrap(_ v: Double) -> Float {
            let u = v / DUST_BOX
            return Float(u - u.rounded(.down))
        }
        state.offset = SIMD3<Float>(wrap(eye.x - drift.x), wrap(eye.y - drift.y), wrap(eye.z - drift.z))
        // Apparent motion of the air past us, held for about a thirtieth of a second.
        let hold = 0.03
        state.streak = SIMD3<Float>(Float((velocity.x - WIND.x) * hold), Float((velocity.y - WIND.y) * hold), Float((velocity.z - WIND.z) * hold))
        let speed = hyp(velocity.x, velocity.y, velocity.z)
        state.strength = Float(0.22 + min(0.4, speed / 150))
    }
}
