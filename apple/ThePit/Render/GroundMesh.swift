// The shape of the ground mesh, and the light baked onto it.
//
// Built for frame rate. The ground is ONE mesh: a set of square rings centred on the camera, each
// twice as coarse as the one inside it, whose vertices read their heights from a texture as they
// are drawn. It moves with the camera in steps of the coarsest ring's spacing, so every vertex
// always lands on the same height samples: nothing swims, and the finest ring is the simulation's
// own grid. That makes all the ground, out to the horizon, two draw calls.
//
// Lighting (low sun with soft shadows, sky light, beacon glow) is baked at load into one texture
// laid over the whole map.

import Foundation

/// In place of a radius: nothing has collapsed.
let NO_COLLAPSE = 1e9

/// Horizon colours for the dusk look, shared with the sky so haze and sky meet seamlessly.
enum Dusk {
    static let horizonWarm = SIMD3<Float>(0.99, 0.56, 0.33)
    static let horizonCool = SIMD3<Float>(0.47, 0.36, 0.56)
    static let mid = SIMD3<Float>(0.24, 0.2, 0.44)
    static let zenith = SIMD3<Float>(0.045, 0.06, 0.17)
}

/// Cells along one side of each ring of the ground mesh, and how many rings there are.
private let RING_CELLS = 128
private let RING_LEVELS = 5
/// The ground mesh is cut like a cake into this many wedges about its centre, so that only the ones
/// in front of the camera need drawing. Everything within CORE_RADIUS of the centre is always
/// drawn, because the camera is somewhere in there and can see the ground around it in any direction.
private let WEDGES = 16
private let CORE_RADIUS = 160.0

/// Which wedge of the ground mesh the point (x, z) from its centre belongs to, or -1 for the core.
private func wedgeOf(_ x: Double, _ z: Double) -> Int {
    if x * x + z * z < CORE_RADIUS * CORE_RADIUS { return -1 }
    let turn = atan2(z, x) / (Double.pi * 2)
    return Int(((turn - turn.rounded(.down)) * Double(WEDGES)).rounded(.down)) % WEDGES
}

/// The ground mesh: square rings about the origin, the first a full grid of `cell`-sized squares
/// and each one after it twice as coarse with the middle left out, where the finer ring is. Where
/// two rings meet, the finer one has twice as many vertices along the join, so the surfaces can part
/// by a little; a skirt hanging from each side of every join fills the gap.
struct GroundMesh {
    /// x, y, z for each vertex: its offset from the mesh's centre in x and z, and in y how far a
    /// skirt vertex hangs below the surface.
    private(set) var positions: [Float] = []
    /// Triangles that are always drawn.
    private(set) var core: [UInt32] = []
    /// Every wedge twice, one lap after another: any run of neighbouring wedges, including one that
    /// wraps past the last, is then one unbroken stretch of the list and so one draw call.
    private(set) var arc: [UInt32] = []
    /// Where each wedge's triangles start in `arc`.
    private(set) var starts: [Int] = []
    /// The mesh is re-centred on the camera in steps of this many metres.
    let snap: Double

    init(cellSize: Double) {
        let cells = RING_CELLS
        let half = cells / 2
        let quarter = cells / 4
        snap = cellSize * pow(2, Double(RING_LEVELS - 1))
        var positions: [Float] = []
        var core: [UInt32] = []
        var wedges = [[UInt32]](repeating: [], count: WEDGES)

        /// File a triangle under the core or the wedge its centre lies in.
        func triangle(_ a: Int, _ b: Int, _ c: Int) {
            let x = Double(positions[a * 3] + positions[b * 3] + positions[c * 3]) / 3
            let z = Double(positions[a * 3 + 2] + positions[b * 3 + 2] + positions[c * 3 + 2]) / 3
            let w = wedgeOf(x, z)
            if w < 0 {
                core.append(UInt32(a))
                core.append(UInt32(b))
                core.append(UInt32(c))
            } else {
                wedges[w].append(UInt32(a))
                wedges[w].append(UInt32(b))
                wedges[w].append(UInt32(c))
            }
        }

        for level in 0..<RING_LEVELS {
            let s = cellSize * pow(2, Double(level))
            var ids = [Int](repeating: -1, count: (cells + 1) * (cells + 1))
            /// The surface vertex at grid position (i, j) of this ring.
            func vertex(_ i: Int, _ j: Int) -> Int {
                let key = (j + half) * (cells + 1) + (i + half)
                if ids[key] >= 0 { return ids[key] }
                let id = positions.count / 3
                positions.append(Float(Double(i) * s))
                positions.append(0)
                positions.append(Float(Double(j) * s))
                ids[key] = id
                return id
            }
            func inHole(_ i: Int, _ j: Int) -> Bool {
                level > 0 && i >= -quarter && i < quarter && j >= -quarter && j < quarter
            }
            for j in -half..<half {
                for i in -half..<half {
                    if inHole(i, j) { continue }
                    let a = vertex(i, j)
                    let b = vertex(i + 1, j)
                    let c = vertex(i, j + 1)
                    let d = vertex(i + 1, j + 1)
                    triangle(a, c, b)
                    triangle(b, c, d)
                }
            }
            /// A strip hanging `drop` below the surface along the edge from (i0, j0) to (i1, j1).
            func skirt(_ i0: Int, _ j0: Int, _ i1: Int, _ j1: Int, _ drop: Double) {
                let a = vertex(i0, j0)
                let b = vertex(i1, j1)
                let c = positions.count / 3
                positions.append(Float(Double(i0) * s))
                positions.append(Float(drop))
                positions.append(Float(Double(j0) * s))
                positions.append(Float(Double(i1) * s))
                positions.append(Float(drop))
                positions.append(Float(Double(j1) * s))
                triangle(a, c, b)
                triangle(b, c, c + 1)
            }
            // Outer edge: this ring is the finer side of the join with the next one out.
            for k in -half..<half {
                skirt(k, -half, k + 1, -half, s * 2)
                skirt(k, half, k + 1, half, s * 2)
                skirt(-half, k, -half, k + 1, s * 2)
                skirt(half, k, half, k + 1, s * 2)
            }
            // Inner edge: the coarser side of the join with the ring inside.
            if level > 0 {
                for k in -quarter..<quarter {
                    skirt(k, -quarter, k + 1, -quarter, s)
                    skirt(k, quarter, k + 1, quarter, s)
                    skirt(-quarter, k, -quarter, k + 1, s)
                    skirt(quarter, k, quarter, k + 1, s)
                }
            }
        }

        var list: [UInt32] = []
        var starts: [Int] = []
        for _ in 0..<2 {
            for w in wedges {
                starts.append(list.count)
                list.append(contentsOf: w)
            }
        }
        starts.append(list.count)
        self.positions = positions
        self.core = core
        self.arc = list
        self.starts = starts
    }

    /// Choose which wedges to draw for a camera looking along `yaw` and `pitch` (radians, as the
    /// game measures them) with the given fields of view. Returns where in `arc` to start and how
    /// many indices to draw.
    func aim(yaw: Double, pitch: Double, verticalFov: Double, aspect: Double) -> (start: Int, count: Int) {
        let tanV = tan(verticalFov / 2)
        let tanH = tanV * aspect
        // How far to either side of straight ahead the corners of the view reach, measured round
        // the compass. It widens as the view tilts up or down, and once the view takes in the point
        // overhead or underfoot it is everything.
        let ahead = cos(abs(pitch)) - tanV * sin(abs(pitch))
        var first = 0
        var count = WEDGES
        if ahead > 0.12 {
            // Plus a margin, because wedges are measured from the mesh's centre and the camera is only near it.
            let reach = atan2(tanH, ahead) + (24 * Double.pi) / 180
            if reach < Double.pi {
                // The game's yaw 0 looks down -z and turns anticlockwise seen from above.
                let heading = atan2(-cos(yaw), -sin(yaw))
                let size = (Double.pi * 2) / Double(WEDGES)
                let from = Int(((heading - reach) / size).rounded(.down))
                let to = Int(((heading + reach) / size).rounded(.down))
                count = min(WEDGES, to - from + 1)
                first = ((from % WEDGES) + WEDGES) % WEDGES
            }
        }
        let start = starts[first]
        let end = starts[first + count]
        return (start, end - start)
    }
}

// MARK: - Baked light

/// Radius of the pool of light a beacon throws on the sand.
private let POOL_RADIUS = 110.0

@inline(__always) private func byte(_ v: Double) -> UInt8 {
    v <= 0 ? 0 : v >= 1 ? 255 : UInt8((v * 255 + 0.5).rounded(.down))
}

/// Light for the whole terrain, one RGBA texel per height sample: surface normal x and z, how much
/// of the sun gets through, and how strongly the nearest beacon lights the sand there.
func bakeTerrainLight(_ t: Heightfield, _ map: MapData) -> [UInt8] {
    let n = t.cells + 1
    let cs = t.cellSize
    let H = t.data.values
    var light = [UInt8](repeating: 0, count: n * n * 4)
    let sun = map.sunDir
    let maxY = t.maxY
    let origin = t.origin
    let inv = 1 / cs
    let PENUMBRA = 0.035
    let cells = Double(t.cells)
    let beacons = map.beacons

    // Bilinear height: plenty for shadow rays, and much cheaper than bicubic.
    @inline(__always) func heightAt(_ x: Double, _ z: Double) -> Double {
        var gx = (x - origin) * inv
        var gz = (z - origin) * inv
        if gx < 0 { gx = 0 } else if gx > cells - 1e-3 { gx = cells - 1e-3 }
        if gz < 0 { gz = 0 } else if gz > cells - 1e-3 { gz = cells - 1e-3 }
        let i = Int(gx)
        let j = Int(gz)
        let fx = gx - Double(i)
        let fz = gz - Double(j)
        let k = j * n + i
        let h0 = Double(H[k])
        let h1 = Double(H[k + 1])
        let h2 = Double(H[k + n])
        let h3 = Double(H[k + n + 1])
        let a = h0 + (h1 - h0) * fx
        let b = h2 + (h3 - h2) * fx
        return a + (b - a) * fz
    }

    light.withUnsafeMutableBufferPointer { out in
        let base = out.baseAddress!
        // (Each row writes only its own texels, so the rows can be done side by side.)
        DispatchQueue.concurrentPerform(iterations: n) { j in
            let z = origin + Double(j) * cs
            let jm = max(j - 1, 0)
            let jp = min(j + 1, n - 1)
            for i in 0..<n {
                let x = origin + Double(i) * cs
                let k = j * n + i
                let h = Double(H[k])
                // Normal from central differences.
                let im = max(i - 1, 0)
                let ip = min(i + 1, n - 1)
                let hx = Double(H[j * n + ip] - H[j * n + im]) / (Double(ip - im) * cs)
                let hz = Double(H[jp * n + i] - H[jm * n + i]) / (Double(jp - jm) * cs)
                let nl = 1 / (hx * hx + 1 + hz * hz).squareRoot()
                let nx = -hx * nl
                let ny = nl
                let nz = -hz * nl

                // How much sun reaches this point: a soft shadow from marching towards it over the
                // terrain. Faces turned well away from the sun are dark whatever is in the way, so
                // they skip the march.
                var lit = 0.0
                if nx * sun.x + ny * sun.y + nz * sun.z > -0.15 {
                    lit = 1
                    var step = cs * 1.5
                    var d = step
                    while lit > 0 {
                        let ry = h + 0.4 + sun.y * d
                        if ry > maxY { break }
                        let clearance = (ry - heightAt(x + sun.x * d, z + sun.z * d)) / d
                        let v = clearance / PENUMBRA
                        if v < lit { lit = v < 0 ? 0 : v }
                        step *= 1.09
                        d += step
                    }
                }
                // The outermost samples also stand for everything beyond the map, which is open, sunlit plain.
                if i < 2 || j < 2 || i > n - 3 || j > n - 3 { lit = 1 }
                base[k * 4] = byte(nx * 0.5 + 0.5)
                base[k * 4 + 1] = byte(nz * 0.5 + 0.5)
                base[k * 4 + 2] = byte(lit)

                // Landmarks cast a pool of light onto the sand around them.
                var pool = 0.0
                for bc in beacons {
                    let dx = x - bc.x
                    let dz = z - bc.z
                    let d2 = dx * dx + dz * dz
                    if d2 < POOL_RADIUS * POOL_RADIUS {
                        let f = 1 - d2.squareRoot() / POOL_RADIUS
                        pool = max(pool, f * f * 0.9)
                    }
                }
                base[k * 4 + 3] = byte(pool)
            }
        }

        // Soften the shadows by a texel each way: a hard edge stored at one sample per four metres
        // would otherwise show as a staircase when seen up close.
        var row = [Float](repeating: 0, count: n)
        for j in 0..<n {
            for i in 0..<n { row[i] = Float(base[(j * n + i) * 4 + 2]) }
            for i in 1..<(n - 1) { base[(j * n + i) * 4 + 2] = UInt8((row[i - 1] + 2 * row[i] + row[i + 1]) / 4) }
        }
        for i in 0..<n {
            for j in 0..<n { row[j] = Float(base[(j * n + i) * 4 + 2]) }
            for j in 1..<(n - 1) { base[(j * n + i) * 4 + 2] = UInt8((row[j - 1] + 2 * row[j] + row[j + 1]) / 4) }
        }
    }
    return light
}

/// Which beacon's colour lights the sand where: the colour of the nearest one, on a coarse grid.
/// Pools are far smaller than the gaps between beacons, so the grid's blocky edges fall where no
/// pool reaches.
func bakePoolColors(_ t: Heightfield, _ map: MapData, size: Int = 64) -> [UInt8] {
    var data = [UInt8](repeating: 0, count: size * size * 4)
    let span = Double(t.cells) * t.cellSize
    for j in 0..<size {
        for i in 0..<size {
            let x = t.origin + ((Double(i) + 0.5) / Double(size)) * span
            let z = t.origin + ((Double(j) + 0.5) / Double(size)) * span
            var best = Double.infinity
            var color = (0.0, 0.0, 0.0)
            for bc in map.beacons {
                let d = (x - bc.x) * (x - bc.x) + (z - bc.z) * (z - bc.z)
                if d < best {
                    best = d
                    color = bc.color
                }
            }
            let k = (j * size + i) * 4
            data[k] = UInt8((min(1, color.0) * 255).rounded())
            data[k + 1] = UInt8((min(1, color.1) * 255).rounded())
            data[k + 2] = UInt8((min(1, color.2) * 255).rounded())
            data[k + 3] = 255
        }
    }
    return data
}
