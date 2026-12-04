// Visual effects. Everything here is made of light: bursts, rings, motes and the dynamic lights
// that let shots illuminate the ground they pass over. There is no smoke, fire or scorching
// anywhere. This file only works out what there is to draw; Renderer.swift draws it.

import Foundation
import simd

typealias RGBA = (Double, Double, Double, Double)
/// A colour to recast an effect in (display rgb, 0...1), or nil to leave it as designed.
typealias Tint = (Double, Double, Double)?

/// What the sprite shader is given for each sprite: where and how big, and its colour. The alpha
/// also says which shape it is (see Shaders.metal).
struct SpriteInstance {
    var posSize: SIMD4<Float>
    var color: SIMD4<Float>
}

struct ShellInstance {
    var posRadius: SIMD4<Float>
    /// a: opacity
    var color: SIMD4<Float>
}

struct PoolInstance {
    var posSize: SIMD4<Float>
    var normal: SIMD4<Float>
    var color: SIMD4<Float>
}

private struct Particle {
    var pos: SIMD3<Float>
    var vel: SIMD3<Float>
    var life: Float
    var maxLife: Float
    var size0: Float
    var size1: Float
    var color0: SIMD4<Float>
    var color1: SIMD4<Float>
    var gravity: Float
    /// Fraction of velocity lost per second.
    var drag: Float
}

/// Short-lived sprites, and the sprites that are drawn for one frame only. All of them go to the
/// screen in one draw call, however many there are.
final class ParticleSystem {
    let max: Int
    private var particles: [Particle] = []
    /// Sprites to draw this frame only.
    private var frame: [SpriteInstance] = []
    /// What to draw, as of the last update().
    private(set) var instances: [SpriteInstance] = []

    init(max: Int) {
        self.max = max
        particles.reserveCapacity(max)
        instances.reserveCapacity(max)
    }

    var activeCount: Int { particles.count }

    func spawn(
        x: Double, y: Double, z: Double, vx: Double = 0, vy: Double = 0, vz: Double = 0, life: Double, size0: Double, size1: Double? = nil,
        color0: RGBA, color1: RGBA? = nil, gravity: Double = 0, drag: Double = 0
    ) {
        if particles.count >= max { return }
        let c0 = SIMD4<Float>(Float(color0.0), Float(color0.1), Float(color0.2), Float(color0.3))
        // The end colour defaults to the start colour at zero alpha.
        let c1 = color1.map { SIMD4<Float>(Float($0.0), Float($0.1), Float($0.2), Float($0.3)) } ?? SIMD4<Float>(c0.x, c0.y, c0.z, 0)
        particles.append(
            Particle(
                pos: SIMD3<Float>(Float(x), Float(y), Float(z)), vel: SIMD3<Float>(Float(vx), Float(vy), Float(vz)), life: Float(life), maxLife: Float(life),
                size0: Float(size0), size1: Float(size1 ?? size0), color0: c0, color1: c1, gravity: Float(gravity), drag: Float(drag)))
    }

    /// Draw one glow this frame, in the same draw call as the particles. This is how everything
    /// that is simply "a light" gets on screen (orbs, halos, shots). Call before update().
    func sprite(_ x: Double, _ y: Double, _ z: Double, _ size: Double, _ r: Double, _ g: Double, _ b: Double, _ a: Double) {
        push(x, y, z, size, r, g, b, a > 1 ? 1 : a)
    }

    /// Draw one solid polygon of light this frame, `size` from corner to opposite corner. `shape`
    /// is an index into SHAPE_NAMES.
    func poly(_ x: Double, _ y: Double, _ z: Double, _ size: Double, _ r: Double, _ g: Double, _ b: Double, _ a: Double, _ shape: Int) {
        push(x, y, z, size, r, g, b, 10 + Double(shape) * 2 + (a > 0.999 ? 0.999 : a))
    }

    /// A thin ring of colour, for this frame only.
    func ring(_ x: Double, _ y: Double, _ z: Double, _ size: Double, _ r: Double, _ g: Double, _ b: Double, _ a: Double) {
        push(x, y, z, size, r, g, b, 3 + (a > 1 ? 1 : a))
    }

    /// One solid ball of light this frame, `size` across: bright white in the middle, the given
    /// colour at its rim, with a definite edge.
    func disc(_ x: Double, _ y: Double, _ z: Double, _ size: Double, _ r: Double, _ g: Double, _ b: Double, _ a: Double) {
        push(x, y, z, size, r, g, b, 1 + (a > 1 ? 1 : a))
    }

    @inline(__always) private func push(_ x: Double, _ y: Double, _ z: Double, _ size: Double, _ r: Double, _ g: Double, _ b: Double, _ a: Double) {
        frame.append(SpriteInstance(posSize: SIMD4<Float>(Float(x), Float(y), Float(z), Float(size)), color: SIMD4<Float>(Float(r), Float(g), Float(b), Float(a))))
    }

    func clear() {
        particles.removeAll(keepingCapacity: true)
        frame.removeAll(keepingCapacity: true)
        instances.removeAll(keepingCapacity: true)
    }

    func update(_ dt: Double) {
        let step = Float(dt)
        instances.removeAll(keepingCapacity: true)
        var i = 0
        while i < particles.count {
            var p = particles[i]
            let life = p.life - step
            if life <= 0 {
                // Remove by moving the last particle into this slot.
                particles.swapAt(i, particles.count - 1)
                particles.removeLast()
                continue
            }
            p.life = life
            let damp = Swift.max(0, 1 - p.drag * step)
            p.vel.x *= damp
            p.vel.y = p.vel.y * damp - p.gravity * step
            p.vel.z *= damp
            p.pos += p.vel * step
            particles[i] = p
            let t = 1 - life / p.maxLife
            instances.append(SpriteInstance(posSize: SIMD4<Float>(p.pos, p.size0 + (p.size1 - p.size0) * t), color: p.color0 + (p.color1 - p.color0) * t))
            i += 1
        }
        // This frame's sprites go after the live particles.
        let room = max - instances.count
        if frame.count <= room {
            instances.append(contentsOf: frame)
        } else if room > 0 {
            instances.append(contentsOf: frame[0..<room])
        }
        frame.removeAll(keepingCapacity: true)
    }
}

private struct TimedLight {
    var x = 0.0
    var y = 0.0
    var z = 0.0
    var r = 0.0
    var g = 0.0
    var b = 0.0
    var radius = 0.0
    var life = 0.0
    var maxLife = 1.0
}

private struct Shell {
    var pos = Vec3()
    var color = (1.0, 1.0, 1.0)
    var age = 0.0
    var life = 1.0
    var r0 = 0.0
    var r1 = 1.0
    var opacity = 1.0
    var active = false
}

private struct GroundRing {
    var x: Double
    var y: Double
    var z: Double
    var r: Double
    var g: Double
    var b: Double
    var age: Double
    var life: Double
    var r0: Double
    var r1: Double
    var width: Double
}

private struct ScoredLight {
    var score: Double
    var x: Double
    var y: Double
    var z: Double
    var r: Double
    var g: Double
    var b: Double
    var radius: Double
}

@inline(__always) private func rand(_ a: Double, _ b: Double) -> Double {
    a + Double.random(in: 0..<1) * (b - a)
}

/// Random unit vector in the hemisphere around a normal, biased by `spread` (1 = full hemisphere).
private func hemi(_ nx: Double, _ ny: Double, _ nz: Double, _ spread: Double = 1) -> Vec3 {
    var x = 0.0
    var y = 0.0
    var z = 0.0
    var l = 0.0
    repeat {
        x = Double.random(in: 0..<1) * 2 - 1
        y = Double.random(in: 0..<1) * 2 - 1
        z = Double.random(in: 0..<1) * 2 - 1
        l = x * x + y * y + z * z
    } while l > 1 || l < 1e-4
    l = l.squareRoot()
    x /= l
    y /= l
    z /= l
    if x * nx + y * ny + z * nz < 0 {
        x = -x
        y = -y
        z = -z
    }
    // Blend towards the normal to narrow the cone.
    x = nx + (x - nx) * spread
    y = ny + (y - ny) * spread
    z = nz + (z - nz) * spread
    l = (x * x + y * y + z * z).squareRoot()
    if l == 0 { l = 1 }
    return Vec3(x / l, y / l, z / l)
}

/// The same light in somebody's own colour. Saturated colours go to theirs; whites stay white, so
/// cores still read as bright.
private struct Recast {
    var on = false
    var tr = 1.0
    var tg = 1.0
    var tb = 1.0

    init(_ color: Tint) {
        guard let color else { return }
        let m = max(color.0, color.1, color.2, 1e-3)
        on = true
        tr = color.0 / m
        tg = color.1 / m
        tb = color.2 / m
    }

    func callAsFunction(_ c: RGBA) -> RGBA {
        if !on { return c }
        let hi = max(c.0, c.1, c.2)
        let lo = min(c.0, c.1, c.2)
        let k = hi > 0 ? ((hi - lo) / hi).squareRoot() : 0
        return (c.0 + (hi * tr - c.0) * k, c.1 + (hi * tg - c.1) * k, c.2 + (hi * tb - c.2) * k, c.3)
    }
}

/// `color` rounded to what a screen can show, or the fallback if there is none.
private func hexOf(_ color: Tint, _ fallback: UInt32) -> UInt32 {
    guard let color else { return fallback }
    func byte(_ v: Double) -> UInt32 { UInt32(max(0, min(255, (v * 255).rounded()))) }
    return byte(color.0) << 16 | byte(color.1) << 8 | byte(color.2)
}

let TERRAIN_DLIGHTS = 6
let TERRAIN_RINGS = 3
/// The most sprites of each kind on screen at once.
let ADDITIVE_MAX = 4000
let SOLID_MAX = 256

final class Effects {
    let additive = ParticleSystem(max: ADDITIVE_MAX)
    /// Players' bodies: drawn solid, so that each keeps its colour whatever is behind it.
    let solid = ParticleSystem(max: SOLID_MAX)

    private var lights: [TimedLight] = []
    /// Lights submitted for just this frame (projectile glows).
    private var frameLights: [ScoredLight] = []
    private var shells = [Shell](repeating: Shell(), count: 8)
    private var groundRings: [GroundRing] = []
    private var scratch: [ScoredLight] = []

    // What the ground shader draws, as of the last update().
    private(set) var lightPos = [SIMD4<Float>](repeating: SIMD4<Float>(0, -1e4, 0, 1), count: TERRAIN_DLIGHTS)
    private(set) var lightColor = [SIMD4<Float>](repeating: .zero, count: TERRAIN_DLIGHTS)
    private(set) var lightCount = 0
    private(set) var ringPos = [SIMD4<Float>](repeating: SIMD4<Float>(0, -1e4, 0, 0), count: TERRAIN_RINGS)
    private(set) var ringCol = [SIMD4<Float>](repeating: SIMD4<Float>(0, 0, 0, 1), count: TERRAIN_RINGS)
    private(set) var ringCount = 0
    private(set) var shellInstances: [ShellInstance] = []

    /// Forget everything in the air (a new match).
    func clear() {
        additive.clear()
        solid.clear()
        lights.removeAll(keepingCapacity: true)
        frameLights.removeAll(keepingCapacity: true)
        groundRings.removeAll(keepingCapacity: true)
        for i in shells.indices { shells[i].active = false }
    }

    // MARK: Lights

    /// A light that fades out over `life` seconds.
    func addLight(_ x: Double, _ y: Double, _ z: Double, _ r: Double, _ g: Double, _ b: Double, _ radius: Double, _ life: Double) {
        let light = TimedLight(x: x, y: y, z: z, r: r, g: g, b: b, radius: radius, life: life, maxLife: life)
        if let i = lights.firstIndex(where: { $0.life <= 0 }) {
            lights[i] = light
        } else if lights.count < 32 {
            lights.append(light)
        }
    }

    /// A light for this frame only; call every frame for moving sources.
    func frameLight(_ x: Double, _ y: Double, _ z: Double, _ r: Double, _ g: Double, _ b: Double, _ radius: Double) {
        frameLights.append(ScoredLight(score: 0, x: x, y: y, z: z, r: r, g: g, b: b, radius: radius))
    }

    private func uploadLights(_ cam: Vec3) {
        scratch.removeAll(keepingCapacity: true)
        func push(_ x: Double, _ y: Double, _ z: Double, _ r: Double, _ g: Double, _ b: Double, _ radius: Double) {
            let d = hyp(x - cam.x, y - cam.y, z - cam.z)
            // Prefer lights that are bright, large and near the viewer.
            scratch.append(ScoredLight(score: ((r + g + b) * radius) / (4 + d), x: x, y: y, z: z, r: r, g: g, b: b, radius: radius))
        }
        for l in lights where l.life > 0 {
            let k = l.life / l.maxLife
            let f = k * k
            push(l.x, l.y, l.z, l.r * f, l.g * f, l.b * f, l.radius * (0.6 + 0.4 * k))
        }
        for l in frameLights { push(l.x, l.y, l.z, l.r, l.g, l.b, l.radius) }
        frameLights.removeAll(keepingCapacity: true)

        let n = scratch.count
        let cap = TERRAIN_DLIGHTS
        if n > cap {
            // Partial selection sort: only the top few matter.
            for i in 0..<cap {
                var best = i
                for j in (i + 1)..<n where scratch[j].score > scratch[best].score { best = j }
                if best != i { scratch.swapAt(i, best) }
            }
        }
        lightCount = min(n, cap)
        for i in 0..<cap {
            if i < n {
                let e = scratch[i]
                lightPos[i] = SIMD4<Float>(Float(e.x), Float(e.y), Float(e.z), Float(e.radius))
                lightColor[i] = SIMD4<Float>(Float(e.r), Float(e.g), Float(e.b), 0)
            } else {
                lightPos[i] = SIMD4<Float>(0, -1e4, 0, 1)
                lightColor[i] = .zero
            }
        }
    }

    // MARK: Shells and rings

    /// An expanding translucent sphere: reads as the volume a blast covers.
    private func shell(_ pos: Vec3, _ r0: Double, _ r1: Double, _ life: Double, _ color: UInt32, _ opacity: Double) {
        let i = shells.firstIndex(where: { !$0.active }) ?? 0
        let c = rgb(hex: color)
        shells[i] = Shell(pos: pos, color: (c.r, c.g, c.b), age: 0, life: life, r0: r0, r1: r1, opacity: opacity, active: true)
    }

    /// A ring of light racing outwards across the ground from a point; the terrain shader draws it.
    private func groundRing(_ pos: Vec3, _ r0: Double, _ r1: Double, _ life: Double, _ color: UInt32, _ strength: Double) {
        if groundRings.count >= TERRAIN_RINGS { groundRings.removeFirst() }
        let c = rgb(hex: color)
        groundRings.append(
            GroundRing(
                x: pos.x, y: pos.y, z: pos.z, r: srgbToLinear(c.r) * strength, g: srgbToLinear(c.g) * strength, b: srgbToLinear(c.b) * strength, age: 0, life: life,
                r0: r0, r1: r1, width: max(0.25, r1 * 0.1)))
    }

    // MARK: The effects themselves

    /// Blast orb bursting. `splashRadius` sizes the ring and shell so the damage area is readable.
    /// Every burst and wake takes a colour: whose shot it was.
    func blast(_ pos: Vec3, _ normal: Vec3, onSurface: Bool, splashRadius: Double, color: Tint = nil) {
        let tint = Recast(color)
        let nx = normal.x
        let ny = normal.y
        let nz = normal.z
        // Lift the burst off the surface a little.
        let cx = pos.x + nx * 0.3
        let cy = pos.y + ny * 0.3
        let cz = pos.z + nz * 0.3
        let scale = max(1, splashRadius / 3.75)

        let glow = tint((2.6, 1.7, 0.8, 1))
        addLight(cx, cy, cz, glow.0, glow.1, glow.2, 14 * scale, 0.55)

        // Core flash.
        additive.spawn(x: cx, y: cy, z: cz, life: 0.13, size0: 3 * scale, size1: 6.5 * scale, color0: (1, 0.96, 0.85, 1))
        // Blooms of light swelling outwards.
        for _ in 0..<16 {
            let d = hemi(nx, ny, nz, 1)
            let s = rand(1.5, 7) * scale
            additive.spawn(
                x: cx + d.x * 0.2, y: cy + d.y * 0.2, z: cz + d.z * 0.2, vx: d.x * s, vy: d.y * s + 0.6, vz: d.z * s, life: rand(0.22, 0.5),
                size0: rand(0.9, 1.6) * scale, size1: rand(2.0, 3.2) * scale, color0: tint((1, 0.78, 0.4, 0.8)), color1: tint((1, 0.45, 0.12, 0)), drag: 3.2)
        }
        // Motes thrown clear, drifting down as they fade.
        for _ in 0..<28 {
            let d = hemi(nx, ny, nz, 1)
            let s = rand(7, 22) * scale.squareRoot()
            additive.spawn(
                x: cx, y: cy, z: cz, vx: d.x * s, vy: d.y * s + 2, vz: d.z * s, life: rand(0.4, 1.1), size0: rand(0.12, 0.24), size1: 0.03,
                color0: tint((1, 0.9, 0.6, 1)), color1: tint((1, 0.5, 0.15, 0)), gravity: 9, drag: 1.4)
        }

        shell(Vec3(cx, cy, cz), splashRadius * 0.25, splashRadius, 0.32, hexOf(color, 0xffb060), 0.55)
        if onSurface { groundRing(pos, 0.4, splashRadius, 0.36, hexOf(color, 0xffb868), 0.9) }
    }

    func pulseImpact(_ pos: Vec3, _ normal: Vec3, onSurface: Bool, splashRadius: Double, color: Tint = nil) {
        let tint = Recast(color)
        let x = pos.x
        let y = pos.y
        let z = pos.z
        let glow = tint((0.35, 1.1, 1.3, 1))
        addLight(x + normal.x * 0.2, y + normal.y * 0.2, z + normal.z * 0.2, glow.0, glow.1, glow.2, 5, 0.18)
        additive.spawn(x: x, y: y, z: z, life: 0.1, size0: 0.7, size1: 1.5, color0: tint((0.7, 1, 1, 1)))
        for _ in 0..<7 {
            let d = hemi(normal.x, normal.y, normal.z, 1)
            let s = rand(2, 7)
            additive.spawn(
                x: x, y: y, z: z, vx: d.x * s, vy: d.y * s, vz: d.z * s, life: rand(0.12, 0.3), size0: rand(0.16, 0.3), size1: 0.04,
                color0: tint((0.4, 0.95, 1, 1)), color1: tint((0.1, 0.4, 1, 0)), drag: 4)
        }
        if onSurface { groundRing(pos, 0.12, max(splashRadius, 0.7), 0.18, hexOf(color, 0x58e8ff), 0.8) }
    }

    /// A player going out, like a star: a blinding flash, a ball of their own light swelling and
    /// fading, long streaks thrown out in every direction, two shells racing outwards, and embers
    /// that hang and fall. Not to be missed. `hex` is their colour as displayed.
    func starBurst(_ pos: Vec3, hex: UInt32, radius: Double) {
        let x = pos.x
        let y = pos.y
        let z = pos.z
        let c = rgb(hex: hex)
        // (As light, not as paint: this is what gives each burst its depth of colour.)
        let r = srgbToLinear(c.r)
        let g = srgbToLinear(c.g)
        let b = srgbToLinear(c.b)
        addLight(x, y, z, r * 2.4 + 1.2, g * 2.4 + 1.2, b * 2.4 + 1.2, 46, 0.9)
        // The flash, and the ball of light behind it.
        additive.spawn(x: x, y: y, z: z, life: 0.22, size0: radius * 5, size1: radius * 26, color0: (1, 1, 1, 1))
        additive.spawn(x: x, y: y, z: z, life: 0.7, size0: radius * 6, size1: radius * 20, color0: (r * 0.6 + 0.4, g * 0.6 + 0.4, b * 0.6 + 0.4, 0.9), color1: (r, g, b, 0))
        additive.spawn(x: x, y: y, z: z, life: 1.3, size0: radius * 10, size1: radius * 30, color0: (r, g, b, 0.35), color1: (r, g, b, 0))
        // Streaks: each a string of motes flung out along one line, the furthest the fastest.
        for _ in 0..<14 {
            var d = hemi(0, 1, 0, 1)
            if Double.random(in: 0..<1) < 0.5 { d.y = -d.y }
            let reach = rand(26, 60)
            for k in 1...9 {
                let s = (reach * Double(k)) / 9
                additive.spawn(
                    x: x, y: y, z: z, vx: d.x * s, vy: d.y * s, vz: d.z * s, life: rand(0.5, 0.8), size0: 1.1 - Double(k) * 0.07, size1: 0.1,
                    color0: (r * 0.5 + 0.5, g * 0.5 + 0.5, b * 0.5 + 0.5, 1), color1: (r, g, b, 0), drag: 2.2)
            }
        }
        // Embers.
        for _ in 0..<70 {
            var d = hemi(0, 1, 0, 1)
            if Double.random(in: 0..<1) < 0.5 { d.y = -d.y }
            let s = rand(6, 30)
            additive.spawn(
                x: x + d.x * radius, y: y + d.y * radius, z: z + d.z * radius, vx: d.x * s, vy: d.y * s + 4, vz: d.z * s, life: rand(0.8, 2.2),
                size0: rand(0.3, 0.7), size1: 0.05, color0: (r * 0.7 + 0.3, g * 0.7 + 0.3, b * 0.7 + 0.3, 1), color1: (r, g, b, 0), gravity: 9, drag: 1.1)
        }
        shell(pos, radius, radius * 9, 0.4, 0xffffff, 0.8)
        shell(pos, radius * 2, radius * 16, 0.75, hex, 0.6)
        groundRing(pos, 1, 30, 0.7, hex, 1.1)
    }

    /// Someone appearing: a shell of their colour closing in on where they are.
    func botSpawn(_ pos: Vec3, hex: UInt32, radius: Double) {
        shell(pos, radius * 2.8, radius, 0.32, hex, 0.6)
    }

    /// The wake a blast orb leaves; called at even spacing along its path.
    func blastTrail(_ x: Double, _ y: Double, _ z: Double, color: Tint = nil) {
        let tint = Recast(color)
        additive.spawn(
            x: x + rand(-0.05, 0.05), y: y + rand(-0.05, 0.05), z: z + rand(-0.05, 0.05), life: rand(0.22, 0.4), size0: 0.55, size1: 0.08,
            color0: tint((1, 0.72, 0.32, 0.55)), color1: tint((1, 0.35, 0.08, 0)))
    }

    func orbTrail(_ x: Double, _ y: Double, _ z: Double, color: Tint = nil) {
        let tint = Recast(color)
        additive.spawn(x: x, y: y, z: z, life: 0.1, size0: 0.3, size1: 0.08, color0: tint((0.25, 0.85, 1, 0.5)), color1: tint((0.05, 0.3, 1, 0)))
    }

    /// Sand lit up and thrown aside by something skiing: (x, y, z) is the contact point.
    func skiSpray(_ x: Double, _ y: Double, _ z: Double, _ vx: Double, _ vy: Double, _ vz: Double, _ r: Double, _ g: Double, _ b: Double) {
        let speed = hyp(vx, vy, vz)
        let side = (Double.random(in: 0..<1) < 0.5 ? -1.0 : 1.0) * rand(0.15, 0.5)
        // Thrown sideways and a little up, carried along at a fraction of our speed.
        let sx = (-vz / (speed == 0 ? 1 : speed)) * side
        let sz = (vx / (speed == 0 ? 1 : speed)) * side
        additive.spawn(
            x: x + sx * 0.6, y: y + 0.08, z: z + sz * 0.6, vx: vx * 0.35 + sx * speed * 0.25, vy: vy * 0.35 + rand(0.6, 2.4), vz: vz * 0.35 + sz * speed * 0.25,
            life: rand(0.25, 0.6), size0: rand(0.12, 0.26), size1: 0.03, color0: (r, g, b, 0.75), color1: (r * 0.6, g * 0.6, b * 0.6, 0), gravity: 5, drag: 1.2)
    }

    /// Light pouring out of a booster, straight down from (x, y, z).
    func boostExhaust(_ x: Double, _ y: Double, _ z: Double, _ vx: Double, _ vy: Double, _ vz: Double, _ r: Double, _ g: Double, _ b: Double) {
        additive.spawn(
            x: x + rand(-0.15, 0.15), y: y, z: z + rand(-0.15, 0.15), vx: vx * 0.5 + rand(-1, 1), vy: vy * 0.5 - rand(7, 12), vz: vz * 0.5 + rand(-1, 1),
            life: rand(0.18, 0.4), size0: rand(0.35, 0.6), size1: 0.06, color0: (r, g, b, 0.7), color1: (r * 0.5, g * 0.5, b * 0.5, 0), drag: 1.5)
    }

    func update(_ dt: Double, cameraPos: Vec3) {
        additive.update(dt)
        solid.update(dt)

        for i in lights.indices where lights[i].life > 0 { lights[i].life -= dt }
        uploadLights(cameraPos)

        shellInstances.removeAll(keepingCapacity: true)
        for i in shells.indices where shells[i].active {
            shells[i].age += dt
            let s = shells[i]
            let t = s.age / s.life
            if t >= 1 {
                shells[i].active = false
                continue
            }
            // Fast out, slow in.
            let e = 1 - (1 - t) * (1 - t) * (1 - t)
            let radius = s.r0 + (s.r1 - s.r0) * e
            let opacity = s.opacity * (1 - t) * (1 - t)
            shellInstances.append(
                ShellInstance(
                    posRadius: SIMD4<Float>(Float(s.pos.x), Float(s.pos.y), Float(s.pos.z), Float(radius)),
                    color: SIMD4<Float>(Float(s.color.0), Float(s.color.1), Float(s.color.2), Float(opacity))))
        }

        for i in groundRings.indices.reversed() {
            groundRings[i].age += dt
            if groundRings[i].age >= groundRings[i].life { groundRings.remove(at: i) }
        }
        ringCount = min(groundRings.count, TERRAIN_RINGS)
        for i in 0..<TERRAIN_RINGS {
            if i >= groundRings.count {
                ringPos[i] = SIMD4<Float>(0, -1e4, 0, 0)
                ringCol[i] = SIMD4<Float>(0, 0, 0, 1)
                continue
            }
            let g = groundRings[i]
            let t = g.age / g.life
            let e = 1 - (1 - t) * (1 - t) * (1 - t)
            let fade = (1 - t) * (1 - t)
            ringPos[i] = SIMD4<Float>(Float(g.x), Float(g.y), Float(g.z), Float(g.r0 + (g.r1 - g.r0) * e))
            ringCol[i] = SIMD4<Float>(Float(g.r * fade), Float(g.g * fade), Float(g.b * fade), Float(g.width))
        }
    }
}
