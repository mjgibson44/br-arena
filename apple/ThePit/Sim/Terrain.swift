// Heightfield terrain.
//
// A square grid of heights, read back through bicubic (Catmull-Rom) interpolation so the surface and
// its slope are continuous everywhere. That matters for skiing: a faceted surface would bleed a
// little speed at every crease. Rendering uses the same grid, so what you see is what you ride.
//
// The ground can also give way from the outside in (battle royale): beyond `collapseRadius` of the
// centre it has sunk, a little just past the edge and by the full `collapseDepth` a short way
// further out. Everything here that answers a question about the surface answers it for the surface
// as it now is, and the renderer applies the same formula to the same numbers.

import Foundation

struct SurfaceSample {
    /// Height of the surface.
    var y = 0.0
    /// Unit normal of the surface.
    var nx = 0.0
    var ny = 1.0
    var nz = 0.0
}

/// What a sweep along a segment reports.
struct Trace {
    /// 0...1: how far along the move we got before hitting something.
    var fraction = 1.0
    var endpos = Vec3()
    /// Surface normal at the impact point (only meaningful when fraction < 1).
    var normal = Vec3()
    /// The move began under the surface.
    var startSolid = false
}

/// The shape of the drop at the edge of collapsed ground.
let COLLAPSE_WIDTH = 120.0
let COLLAPSE_DEPTH = 300.0

/// The heights themselves, which several heightfields may share (each battle royale takes its own
/// view of the same ground, because its edge moves).
final class HeightData {
    let values: UnsafeMutablePointer<Float>
    let count: Int

    init(count: Int) {
        self.count = count
        values = .allocate(capacity: count)
        values.initialize(repeating: 0, count: count)
    }

    deinit {
        values.deallocate()
    }
}

final class Heightfield {
    /// Cells per side; there are (cells + 1)^2 height samples.
    let cells: Int
    /// Metres per cell.
    let cellSize: Double
    /// World coordinate of sample (0, 0); the field is centred on the origin.
    let origin: Double
    let data: HeightData
    let minY: Double
    let maxY: Double
    /// The ground further than this from the centre has fallen away (infinity: none has).
    var collapseRadius = Double.infinity
    let collapseWidth = COLLAPSE_WIDTH
    let collapseDepth = COLLAPSE_DEPTH
    private let stride: Int
    private let h: UnsafeMutablePointer<Float>

    init(cells: Int, cellSize: Double, data: HeightData) {
        precondition(data.count == (cells + 1) * (cells + 1), "heightfield size mismatch")
        self.cells = cells
        self.cellSize = cellSize
        origin = -Double(cells) * cellSize / 2
        self.data = data
        h = data.values
        stride = cells + 1
        var lo = Float.infinity
        var hi = -Float.infinity
        for i in 0..<data.count {
            let v = data.values[i]
            if v < lo { lo = v }
            if v > hi { hi = v }
        }
        minY = Double(lo)
        maxY = Double(hi)
    }

    /// Another view of the same ground, with an edge of its own.
    convenience init(sharing other: Heightfield) {
        self.init(cells: other.cells, cellSize: other.cellSize, data: other.data)
    }

    /// Half the side length: the field spans [-extent, extent] on X and Z.
    var extent: Double { -origin }

    /// Raw grid sample, clamped at the edges.
    @inline(__always) func at(_ i: Int, _ j: Int) -> Double {
        let n = cells
        let ci = i < 0 ? 0 : i > n ? n : i
        let cj = j < 0 ? 0 : j > n ? n : j
        return Double(h[cj * stride + ci])
    }

    /// How far the ground at a world position has sunk from where it was built.
    func sunk(_ x: Double, _ z: Double) -> Double {
        let R = collapseRadius
        let r2 = x * x + z * z
        if r2 <= R * R { return 0 }
        let k = (r2.squareRoot() - R) / collapseWidth
        return k >= 1 ? collapseDepth : collapseDepth * k * k * (3 - 2 * k)
    }

    /// Height of the surface at a world position.
    func height(_ x: Double, _ z: Double) -> Double {
        let b = built(x, z)
        return collapseRadius == .infinity ? b : b - sunk(x, z)
    }

    /// Height of the surface as it was built, whatever has happened to it since.
    func built(_ x: Double, _ z: Double) -> Double {
        let gx = (x - origin) / cellSize
        let gz = (z - origin) / cellSize
        let fi = gx.rounded(.down)
        let fj = gz.rounded(.down)
        let tx = gx - fi
        let tz = gz - fj
        // (Far outside the map the samples carry on level; keep the indices where they can be clamped.)
        let i = Int(max(-4, min(Double(cells + 4), fi)))
        let j = Int(max(-4, min(Double(cells + 4), fj)))
        // Catmull-Rom weights along X and Z.
        let tx2 = tx * tx
        let tx3 = tx2 * tx
        let ax = -0.5 * tx3 + tx2 - 0.5 * tx
        let bx = 1.5 * tx3 - 2.5 * tx2 + 1
        let cx = -1.5 * tx3 + 2 * tx2 + 0.5 * tx
        let dx = 0.5 * tx3 - 0.5 * tx2
        let tz2 = tz * tz
        let tz3 = tz2 * tz
        let az = -0.5 * tz3 + tz2 - 0.5 * tz
        let bz = 1.5 * tz3 - 2.5 * tz2 + 1
        let cz = -1.5 * tz3 + 2 * tz2 + 0.5 * tz
        let dz = 0.5 * tz3 - 0.5 * tz2

        let n = cells
        if i >= 1 && j >= 1 && i < n - 1 && j < n - 1 {
            // Interior: read the 4x4 neighbourhood directly.
            let s = stride
            var k = (j - 1) * s + i - 1
            let r0 = ax * Double(h[k]) + bx * Double(h[k + 1]) + cx * Double(h[k + 2]) + dx * Double(h[k + 3])
            k += s
            let r1 = ax * Double(h[k]) + bx * Double(h[k + 1]) + cx * Double(h[k + 2]) + dx * Double(h[k + 3])
            k += s
            let r2 = ax * Double(h[k]) + bx * Double(h[k + 1]) + cx * Double(h[k + 2]) + dx * Double(h[k + 3])
            k += s
            let r3 = ax * Double(h[k]) + bx * Double(h[k + 1]) + cx * Double(h[k + 2]) + dx * Double(h[k + 3])
            return az * r0 + bz * r1 + cz * r2 + dz * r3
        }
        var out = 0.0
        for m in 0..<4 {
            let jj = j - 1 + m
            let row = ax * at(i - 1, jj) + bx * at(i, jj) + cx * at(i + 1, jj) + dx * at(i + 2, jj)
            out += (m == 0 ? az : m == 1 ? bz : m == 2 ? cz : dz) * row
        }
        return out
    }

    /// Height and unit normal at a world position.
    func sample(_ x: Double, _ z: Double) -> SurfaceSample {
        let inv = 1 / cellSize
        let gx = (x - origin) * inv
        let gz = (z - origin) * inv
        let fi = gx.rounded(.down)
        let fj = gz.rounded(.down)
        let tx = gx - fi
        let tz = gz - fj
        let i = Int(max(-4, min(Double(cells + 4), fi)))
        let j = Int(max(-4, min(Double(cells + 4), fj)))
        let tx2 = tx * tx
        let tx3 = tx2 * tx
        let tz2 = tz * tz
        let tz3 = tz2 * tz
        // Catmull-Rom weights and their derivatives, along X then Z.
        let x0 = -0.5 * tx3 + tx2 - 0.5 * tx
        let x1 = 1.5 * tx3 - 2.5 * tx2 + 1
        let x2 = -1.5 * tx3 + 2 * tx2 + 0.5 * tx
        let x3 = 0.5 * tx3 - 0.5 * tx2
        let dx0 = -1.5 * tx2 + 2 * tx - 0.5
        let dx1 = 4.5 * tx2 - 5 * tx
        let dx2 = -4.5 * tx2 + 4 * tx + 0.5
        let dx3 = 1.5 * tx2 - tx
        let z0 = -0.5 * tz3 + tz2 - 0.5 * tz
        let z1 = 1.5 * tz3 - 2.5 * tz2 + 1
        let z2 = -1.5 * tz3 + 2 * tz2 + 0.5 * tz
        let z3 = 0.5 * tz3 - 0.5 * tz2
        let dz0 = -1.5 * tz2 + 2 * tz - 0.5
        let dz1 = 4.5 * tz2 - 5 * tz
        let dz2 = -4.5 * tz2 + 4 * tz + 0.5
        let dz3 = 1.5 * tz2 - tz

        var hh = 0.0
        var hx = 0.0
        var hz = 0.0
        for m in 0..<4 {
            let jj = j - 1 + m
            let h0 = at(i - 1, jj)
            let h1 = at(i, jj)
            let h2 = at(i + 1, jj)
            let h3 = at(i + 2, jj)
            let row = x0 * h0 + x1 * h1 + x2 * h2 + x3 * h3
            let drow = dx0 * h0 + dx1 * h1 + dx2 * h2 + dx3 * h3
            let wz = m == 0 ? z0 : m == 1 ? z1 : m == 2 ? z2 : z3
            let dwz = m == 0 ? dz0 : m == 1 ? dz1 : m == 2 ? dz2 : dz3
            hh += wz * row
            hx += wz * drow
            hz += dwz * row
        }
        hx *= inv
        hz *= inv
        let R = collapseRadius
        let r2 = x * x + z * z
        if r2 > R * R {
            // Past the edge: lower, and (on the way down) tilted outwards.
            let r = r2.squareRoot()
            let k = (r - R) / collapseWidth
            if k >= 1 {
                hh -= collapseDepth
            } else {
                hh -= collapseDepth * k * k * (3 - 2 * k)
                let slope = (collapseDepth * 6 * k * (1 - k)) / (collapseWidth * r)
                hx -= slope * x
                hz -= slope * z
            }
        }
        // Normal of y = h(x, z) is (-dh/dx, 1, -dh/dz), normalised.
        let l = 1 / (hx * hx + 1 + hz * hz).squareRoot()
        return SurfaceSample(y: hh, nx: -hx * l, ny: l, nz: -hz * l)
    }

    /// Sweep a point along a segment and report where it first meets the ground.
    func traceRay(_ start: Vec3, _ end: Vec3) -> Trace {
        var tr = Trace()
        let sx = start.x
        let sy = start.y
        let sz = start.z
        let ex = end.x
        let ey = end.y
        let ez = end.z
        var f = 1.0
        scan: do {
            // Entirely above the highest point of the terrain: cannot hit.
            if sy > maxY && ey > maxY { break scan }
            let dx = ex - sx
            let dy = ey - sy
            let dz = ez - sz
            let d0 = sy - height(sx, sz)
            if d0 <= 0 {
                // Started at or under the surface.
                let s = sample(sx, sz)
                tr.startSolid = d0 < -0.01
                tr.normal = Vec3(s.nx, s.ny, s.nz)
                f = 0
                break scan
            }
            // Step no further than half a cell across the ground so no hill is skipped.
            let steps = max(1, Int((hyp(dx, dz) / (cellSize * 0.5)).rounded(.up)))
            var prevT = 0.0
            for s in 1...steps {
                let t = Double(s) / Double(steps)
                if sy + dy * t - height(sx + dx * t, sz + dz * t) <= 0 {
                    // Crossed the surface between prevT and t: bisect for the crossing.
                    var lo = prevT
                    var hi = t
                    for _ in 0..<10 {
                        let mid = (lo + hi) * 0.5
                        if sy + dy * mid - height(sx + dx * mid, sz + dz * mid) > 0 { lo = mid } else { hi = mid }
                    }
                    let sm = sample(sx + dx * lo, sz + dz * lo)
                    tr.normal = Vec3(sm.nx, sm.ny, sm.nz)
                    f = lo
                    break scan
                }
                prevT = t
            }
        }
        tr.fraction = f
        tr.endpos = Vec3(sx + (ex - sx) * f, sy + (ey - sy) * f, sz + (ez - sz) * f)
        return tr
    }

    /// Does the segment pass under the surface anywhere?
    func rayBlocked(_ sx: Double, _ sy: Double, _ sz: Double, _ ex: Double, _ ey: Double, _ ez: Double) -> Bool {
        if sy > maxY && ey > maxY { return false }
        let dx = ex - sx
        let dy = ey - sy
        let dz = ez - sz
        let steps = max(1, Int((hyp(dx, dz) / (cellSize * 0.5)).rounded(.up)))
        // The end points themselves are allowed to rest on the surface.
        if steps < 2 { return false }
        for s in 1..<steps {
            let t = Double(s) / Double(steps)
            if sy + dy * t < height(sx + dx * t, sz + dz * t) { return true }
        }
        return false
    }
}

/// Earliest intersection of the segment start→end with a sphere, as a fraction 0...1 of the segment,
/// or -1 for no hit. A segment starting inside the sphere hits at 0.
func segmentSphere(_ s: Vec3, _ e: Vec3, _ c: Vec3, _ radius: Double) -> Double {
    let dx = e.x - s.x
    let dy = e.y - s.y
    let dz = e.z - s.z
    let mx = s.x - c.x
    let my = s.y - c.y
    let mz = s.z - c.z
    let cc = mx * mx + my * my + mz * mz - radius * radius
    if cc <= 0 { return 0 }
    let a = dx * dx + dy * dy + dz * dz
    if a < 1e-12 { return -1 }
    let b = mx * dx + my * dy + mz * dz
    if b >= 0 { return -1 } // moving away
    let disc = b * b - a * cc
    if disc < 0 { return -1 }
    let t = (-b - disc.squareRoot()) / a
    return t <= 1 ? t : -1
}

/// Where to aim so that a shot of the given speed, fired now from `from`, meets something that is
/// now at `at` and moving at `vel` (relative to whatever the shot inherits from its shooter). `drop`
/// is the downward acceleration to assume for it. Returns the point to aim at and the time of flight.
func leadTarget(from: Vec3, at: Vec3, vel: Vec3, speed: Double, drop: Double) -> (Vec3, Double) {
    var t = from.distance(to: at) / speed
    var out = at
    // The flight time depends on where the target will be, which depends on the flight time: a few
    // rounds of substitution settles it.
    for _ in 0..<5 {
        out = Vec3(at.x + vel.x * t, at.y + vel.y * t - 0.5 * drop * t * t, at.z + vel.z * t)
        t = from.distance(to: out) / speed
    }
    return (out, t)
}

// MARK: Deterministic noise for building terrain

/// Integer lattice hash to [0, 1). Pure arithmetic, so it gives the same field on any machine.
@inline(__always) private func hash2(_ ix: Int, _ iz: Int, _ seed: Int) -> Double {
    var h = UInt32(truncatingIfNeeded: ix) &* 0x27d4_eb2d ^ UInt32(truncatingIfNeeded: iz) &* 0x1656_67b1 ^ UInt32(truncatingIfNeeded: seed) &* 0x9e37_79b1
    h = (h ^ (h >> 15)) &* 0x85eb_ca6b
    h = (h ^ (h >> 13)) &* 0xc2b2_ae35
    return Double(h ^ (h >> 16)) / 4294967296
}

/// Smooth value noise in [0, 1].
func noise2(_ x: Double, _ z: Double, _ seed: Int) -> Double {
    let fxi = x.rounded(.down)
    let fzi = z.rounded(.down)
    let ix = Int(fxi)
    let iz = Int(fzi)
    let fx = x - fxi
    let fz = z - fzi
    // Quintic fade: continuous second derivative, so no visible lattice creases.
    let ux = fx * fx * fx * (fx * (fx * 6 - 15) + 10)
    let uz = fz * fz * fz * (fz * (fz * 6 - 15) + 10)
    let a = hash2(ix, iz, seed)
    let b = hash2(ix + 1, iz, seed)
    let c = hash2(ix, iz + 1, seed)
    let d = hash2(ix + 1, iz + 1, seed)
    return a + (b - a) * ux + (c - a) * uz + (a - b - c + d) * ux * uz
}

/// Fractal noise in roughly [0, 1].
func fbm2(_ x: Double, _ z: Double, _ seed: Int, _ octaves: Int) -> Double {
    var sum = 0.0
    var amp = 0.5
    var total = 0.0
    var fx = x
    var fz = z
    for o in 0..<octaves {
        sum += noise2(fx, fz, seed + o * 101) * amp
        total += amp
        amp *= 0.5
        // Rotate each octave so their lattices don't line up.
        let rx = fx * 1.6 - fz * 1.2
        fz = fx * 1.2 + fz * 1.6
        fx = rx
    }
    return sum / total
}
