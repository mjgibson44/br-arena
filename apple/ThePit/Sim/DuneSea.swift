// "Dune Sea": a vast pit of sand mountains.
//
// A bowl a mile across whose floor is anything but flat: dunes the size of hills, with long crests
// to launch from, broad faces to ski down and deep troughs between them, over slower swells that
// lift whole regions into massifs or sink them into basins. The bowl wall rises well above all of it
// at the edge, so the arena is one enormous half-pipe that always hands your speed back.
//
// The ground is generated from deterministic noise, so it is the same on every machine. The same
// ground serves both modes: a deathmatch has a few bots about it; a battle royale has everyone start
// on a ring near the rim.

import Foundation

/// A pillar of light used as a landmark (visual only).
struct Beacon {
    var x: Double
    var z: Double
    var color: (Double, Double, Double)
    var height: Double
    var radius: Double
}

struct RoyaleSetup {
    /// Everyone starts evenly spaced round a circle of this radius, facing in.
    var ring: Double
    /// Where the edge is once the desert has gone, how many seconds it takes to close from there,
    /// and how front-loaded the closing is.
    var rim: Double
    var close: Double
    var curve: Double
}

struct MapData {
    var name: String
    var terrain: Heightfield
    /// Radius of the play area about the origin.
    var playRadius: Double
    /// Boosters fade out as you approach this height: the roof of the arena.
    var ceiling: Double
    var spawns: [SpawnPoint]
    /// Where each bot first appears (x, z).
    var botHomes: [(Double, Double)]
    /// Projectiles leaving this box are removed.
    var boundsMin: Vec3
    var boundsMax: Vec3
    /// Present on a battle royale map.
    var royale: RoyaleSetup?

    // Lighting and look (the simulation ignores these).
    var sunDir: Vec3
    var sunColor: (Double, Double, Double)
    var skyColor: (Double, Double, Double)
    var ambientColor: (Double, Double, Double)
    var beacons: [Beacon]
}

private let BASE_CELLS = 640
private let CELL_SIZE = 4.0
private let SEED = 20

/// Where the dune floor gives way to the bowl wall, and where the wall crests.
private let PIT_RADIUS = 520.0
private let RIM_RADIUS = 900.0
private let RIM_HEIGHT = 230.0
/// Players are turned back here, most of the way up the wall.
private let PLAY_RADIUS = 850.0
/// Between these distances from the centre the ground levels out, to this height, for good.
private let OUTER_FLAT_START = 1150.0
private let OUTER_FLAT_END = 1250.0
private let OUTER_LEVEL = 24 + RIM_HEIGHT - 110
/// Bots begin at least this far from the first spawn point.
private let BOT_START_DISTANCE = 300.0
/// The solo royale is played on less of the bowl: the ground ends this far out once the desert has
/// gone, everyone starts just inside that, and the edge closes in this many seconds, most of it early.
private let SOLO_RIM = 700.0
private let SOLO_RING = 650.0
private let SOLO_CLOSE = 240.0
private let SOLO_CURVE = 2.0

@inline(__always) private func smooth(_ t: Double) -> Double {
    let c = t < 0 ? 0 : t > 1 ? 1 : t
    return c * c * (3 - 2 * c)
}

/// Height of the sand at a world position.
func duneHeight(_ x: Double, _ z: Double) -> Double {
    let r = hyp(x, z)

    // The pit: a shallow dish, then the wall, then the open desert beyond the rim.
    let d = min(r / PIT_RADIUS, 1)
    let dish = 24 * d * d
    let wall = RIM_HEIGHT * smooth((r - PIT_RADIUS) / (RIM_RADIUS - PIT_RADIUS))
    let beyond = -110 * smooth((r - RIM_RADIUS) / 340)

    // Massifs and basins: whole regions raised or sunk.
    let massif = (noise2(x / 640, z / 640, SEED + 41) - 0.5) * 130

    // Great dunes: long crests lying across the wind. The coordinates are turned off-axis and bent
    // by a slow warp so no two crests run quite parallel.
    let u = x * 0.8 + z * 0.6 + (noise2(x / 420, z / 420, SEED + 3) - 0.5) * 240
    let w = -x * 0.6 + z * 0.8 + (noise2(x / 380, z / 380, SEED + 5) - 0.5) * 180
    let n = noise2(u / 350, w / 225, SEED)
    // Ridged noise gives crests; the constant rounds them off, so they are smooth to ski over.
    let ridge = 2 * n - 1
    let big = (1 - (ridge * ridge + 0.08).squareRoot()) * 88

    // Hills in between, and a gentle swell on top of everything.
    let hills = (fbm2(x / 170, z / 170, SEED + 11, 2) - 0.5) * 54
    let swell = (noise2(x / 56, z / 56, SEED + 19) - 0.5) * 3

    // Some regions are towering dune seas, others merely rolling.
    let drama = 0.5 + 0.8 * smooth(noise2(x / 560, z / 560, SEED + 31) * 1.3 - 0.15)
    // The wall itself is smoother, so it works as a ramp.
    let onWall = 1 - 0.85 * smooth((r - PIT_RADIUS + 60) / (RIM_RADIUS - PIT_RADIUS))

    let h = dish + wall + beyond + (massif + (big + hills) * drama + swell) * onWall
    // Far outside the rim everything settles to one level, and stays there: the map ends on a
    // perfectly flat plain, which the renderer can carry on to the horizon.
    let flat = smooth((r - OUTER_FLAT_START) / (OUTER_FLAT_END - OUTER_FLAT_START))
    return h + (OUTER_LEVEL - h) * flat
}

/// Generate the ground. Takes a moment; `progress` is told how far along it is (0...1).
func buildTerrain(progress: ((Double) -> Void)? = nil) -> Heightfield {
    let cells = BASE_CELLS
    let n = cells + 1
    let data = HeightData(count: n * n)
    let origin = -Double(cells) * CELL_SIZE / 2
    let values = data.values
    let lock = NSLock()
    var done = 0
    DispatchQueue.concurrentPerform(iterations: n) { j in
        let z = origin + Double(j) * CELL_SIZE
        for i in 0..<n {
            values[j * n + i] = Float(duneHeight(origin + Double(i) * CELL_SIZE, z))
        }
        if let progress, j % 16 == 0 {
            lock.lock()
            done += 16
            let f = min(1, Double(done) / Double(n))
            lock.unlock()
            progress(f)
        }
    }
    return Heightfield(cells: cells, cellSize: CELL_SIZE, data: data)
}

/// The highest grid point within `radius` of (cx, cz).
private func highestNear(_ t: Heightfield, _ cx: Double, _ cz: Double, _ radius: Double) -> (Double, Double) {
    var best = -Double.infinity
    var bx = cx
    var bz = cz
    var z = cz - radius
    while z <= cz + radius {
        var x = cx - radius
        while x <= cx + radius {
            if (x - cx) * (x - cx) + (z - cz) * (z - cz) <= radius * radius {
                let h = t.height(x, z)
                if h > best {
                    best = h
                    bx = x
                    bz = z
                }
            }
            x += t.cellSize
        }
        z += t.cellSize
    }
    return (bx, bz)
}

/// Yaw that faces the best run downhill from (x, z).
private func downhillYaw(_ t: Heightfield, _ x: Double, _ z: Double) -> Double {
    var best = Double.infinity
    var yaw = 0.0
    for k in 0..<32 {
        let a = (Double(k) / 32) * Double.pi * 2
        let dx = cos(a)
        let dz = sin(a)
        // Favour a long descent over a short drop.
        let h = t.height(x + dx * 60, z + dz * 60) + t.height(x + dx * 140, z + dz * 140)
        if h < best {
            best = h
            yaw = atan2(-dx, -dz)
        }
    }
    return yaw
}

/// Build the map for a mode on ground built earlier. `bots` is how many opponents a battle royale has.
func buildDuneSea(mode: GameMode, terrain: Heightfield, bots: Int = 9) -> MapData {
    func polar(_ r: Double, _ degrees: Double) -> (Double, Double) {
        let a = degrees * Double.pi / 180
        return (cos(a) * r, sin(a) * r)
    }

    // --- spawns: dune crests with a run downhill in front of you ---
    var spawns: [SpawnPoint] = []
    func addSpawn(_ cx: Double, _ cz: Double, _ search: Double) {
        let (x, z) = highestNear(terrain, cx, cz, search)
        spawns.append(SpawnPoint(pos: Vec3(x, terrain.height(x, z), z), yaw: downhillYaw(terrain, x, z)))
    }
    addSpawn(0, 0, 200)
    for a in [20.0, 92, 164, 236, 308] {
        let (x, z) = polar(340, a)
        addSpawn(x, z, 150)
    }
    let home = spawns[0].pos

    // --- the bots: moving the way players do, and the size players are ---
    var homes: [(Double, Double)] = []
    let royale = mode != .deathmatch
    if royale {
        // (The world lines them up round the ring.)
        homes = Array(repeating: (0, 0), count: bots)
    } else {
        for (r, a) in [(150.0, 60.0), (190, 180), (240, 300), (330, 20), (380, 140), (430, 250)] {
            var (x, z) = polar(r, a)
            // Not on top of where the player starts: a fight should take a moment to find you.
            let dx = x - home.x
            let dz = z - home.z
            var d = hyp(dx, dz)
            if d == 0 { d = 1 }
            if d < BOT_START_DISTANCE {
                x = home.x + (dx / d) * BOT_START_DISTANCE
                z = home.z + (dz / d) * BOT_START_DISTANCE
            }
            homes.append((x, z))
        }
    }

    // --- landmarks: pillars of light around the rim (the middle is left clear: pillars there mean something has fallen) ---
    var beacons: [Beacon] = []
    for k in 0..<6 {
        let (x, z) = polar(RIM_RADIUS, Double(k) * 60 + 30)
        beacons.append(Beacon(x: x, z: z, color: k % 2 == 1 ? (1.0, 0.35, 0.85) : (0.35, 0.85, 1.0), height: 420, radius: 4.5))
    }

    // Low sun: long shadows, and enough dusk for light to read as light.
    let (sunDir, _) = Vec3(0.8, 0.25, -0.54).normalized()

    let extent = terrain.extent + 60
    return MapData(
        name: "Dune Sea",
        terrain: terrain,
        playRadius: PLAY_RADIUS,
        ceiling: terrain.maxY + 250,
        spawns: spawns,
        botHomes: homes,
        // (Deeper in a battle royale, where the ground can fall away from under a shot.)
        boundsMin: Vec3(-extent, terrain.minY - 60 - (royale ? terrain.collapseDepth : 0), -extent),
        boundsMax: Vec3(extent, terrain.maxY + 800, extent),
        royale: royale ? RoyaleSetup(ring: SOLO_RING, rim: SOLO_RIM, close: SOLO_CLOSE, curve: SOLO_CURVE) : nil,
        sunDir: sunDir,
        sunColor: (1.25, 0.62, 0.34),
        skyColor: (0.25, 0.27, 0.48),
        ambientColor: (0.1, 0.09, 0.16),
        beacons: beacons
    )
}
