// A small 3D vector for the simulation.
//
// The simulation has no dependency on Metal, SwiftUI or wall-clock time, so it can be built and run
// on its own (see Tools/SimDump). World space is Y-up and right-handed; 1 unit = 1 metre. Everything
// is in Double so that a given seed and stream of inputs plays out the same on every machine.

import Foundation

struct Vec3: Equatable {
    var x: Double = 0
    var y: Double = 0
    var z: Double = 0

    init() {}

    init(_ x: Double, _ y: Double, _ z: Double) {
        self.x = x
        self.y = y
        self.z = z
    }

    static func + (a: Vec3, b: Vec3) -> Vec3 { Vec3(a.x + b.x, a.y + b.y, a.z + b.z) }
    static func - (a: Vec3, b: Vec3) -> Vec3 { Vec3(a.x - b.x, a.y - b.y, a.z - b.z) }
    static func * (a: Vec3, s: Double) -> Vec3 { Vec3(a.x * s, a.y * s, a.z * s) }
    static prefix func - (a: Vec3) -> Vec3 { Vec3(-a.x, -a.y, -a.z) }

    var length: Double { (x * x + y * y + z * z).squareRoot() }
    var lengthSquared: Double { x * x + y * y + z * z }

    func dot(_ b: Vec3) -> Double { x * b.x + y * b.y + z * b.z }

    func distance(to b: Vec3) -> Double {
        hyp(x - b.x, y - b.y, z - b.z)
    }

    /// Unit vector in the same direction (zero if this has no length), and the original length.
    func normalized() -> (Vec3, Double) {
        let l = length
        if l > 1e-12 {
            let inv = 1 / l
            return (Vec3(x * inv, y * inv, z * inv), l)
        }
        return (Vec3(), l)
    }

    /// a + b * s
    static func ma(_ a: Vec3, _ b: Vec3, _ s: Double) -> Vec3 {
        Vec3(a.x + b.x * s, a.y + b.y * s, a.z + b.z * s)
    }

    static func lerp(_ a: Vec3, _ b: Vec3, _ t: Double) -> Vec3 {
        Vec3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t)
    }
}

/// Length of a 2D or 3D vector, computed the way JavaScript's Math.hypot is (scaled by the largest
/// component, with a compensated sum). It is no more accurate in any way that matters here; it is
/// done this way so the simulation gives the same numbers, to the last digit, as the web version
/// of the game, which is how the port is checked (see Tools/parity).
@inline(__always) func hyp(_ a: Double, _ b: Double) -> Double {
    let x = abs(a)
    let y = abs(b)
    let m = x > y ? x : y
    if m == 0 || m == .infinity { return m }
    let n0 = x / m
    let sum0 = n0 * n0
    // (The first term's compensation is always zero.)
    let n1 = y / m
    let summand = n1 * n1
    let sum1 = sum0 + summand
    return sum1.squareRoot() * m
}

@inline(__always) func hyp(_ a: Double, _ b: Double, _ c: Double) -> Double {
    let x = abs(a)
    let y = abs(b)
    let z = abs(c)
    var m = x > y ? x : y
    if z > m { m = z }
    if m == 0 || m == .infinity { return m }
    let n0 = x / m
    let sum0 = n0 * n0
    let n1 = y / m
    let s1 = n1 * n1
    let sum1 = sum0 + s1
    let comp1 = (sum1 - sum0) - s1
    let n2 = z / m
    let s2 = n2 * n2 - comp1
    let sum2 = sum1 + s2
    return sum2.squareRoot() * m
}

/// What JavaScript's Math.round does: halves go up. (Swift's own rounds them away from zero.)
@inline(__always) func roundHalfUp(_ v: Double) -> Double { (v + 0.5).rounded(.down) }

/// View basis from yaw and pitch (radians). Yaw 0 looks down -Z, positive yaw turns left
/// (anticlockwise seen from above), positive pitch looks up.
func viewForward(yaw: Double, pitch: Double) -> Vec3 {
    let cp = cos(pitch)
    return Vec3(-sin(yaw) * cp, sin(pitch), -cos(yaw) * cp)
}

func viewBasis(yaw: Double, pitch: Double) -> (forward: Vec3, right: Vec3, up: Vec3) {
    let sy = sin(yaw)
    let cy = cos(yaw)
    let sp = sin(pitch)
    let cp = cos(pitch)
    return (Vec3(-sy * cp, sp, -cy * cp), Vec3(cy, 0, -sy), Vec3(sy * sp, cp, cy * sp))
}

/// Small deterministic generator (mulberry32). The simulation never asks the system for a random
/// number, so a given seed and stream of inputs always replays identically.
final class Rng {
    private var s: UInt32

    init(seed: UInt32) {
        s = seed
    }

    /// Uniform in [0, 1).
    func next() -> Double {
        s = s &+ 0x6d2b_79f5
        var t = s
        t = (t ^ (t >> 15)) &* (t | 1)
        t ^= t &+ ((t ^ (t >> 7)) &* (t | 61))
        return Double(t ^ (t >> 14)) / 4294967296
    }

    func range(_ lo: Double, _ hi: Double) -> Double {
        lo + (hi - lo) * next()
    }

    func int(_ n: Int) -> Int {
        Int((next() * Double(n)).rounded(.down))
    }
}
