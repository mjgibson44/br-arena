// Runs the simulation headless with a fixed script of inputs and prints its state as it goes, one
// line of JSON per sampled tick. Tools/parity/dump.ts prints the same from the web version's
// simulation, and Tools/parity/compare.py checks one against the other.
//
//   SimDump <deathmatch|royale> [ticks] [seed] [every]

import Foundation

let args = CommandLine.arguments
let mode: GameMode = args.count > 1 && args[1] == "royale" ? .royale : .deathmatch
let ticks = args.count > 2 ? Int(args[2]) ?? 2400 : 2400
let seed = args.count > 3 ? UInt32(args[3]) ?? 1337 : 1337
let every = args.count > 4 ? Int(args[4]) ?? 1 : 1

func num(_ v: Double) -> String {
    if v.isInfinite { return v > 0 ? "1e999" : "-1e999" }
    return String(format: "%.17g", v)
}

func line(_ fields: [(String, String)]) {
    print("{" + fields.map { "\"\($0.0)\":\($0.1)" }.joined(separator: ",") + "}")
}

let t0 = Date()
let terrain = buildTerrain()
let buildSeconds = Date().timeIntervalSince(t0)
FileHandle.standardError.write("terrain built in \(String(format: "%.2f", buildSeconds)) s\n".data(using: .utf8)!)

// The ground: a few heights, and its extremes.
var probes: [String] = []
for (x, z) in [(0.0, 0.0), (13.7, -402.25), (-611.5, 240.125), (880.0, 30.0), (1270.0, -1270.0), (301.3, 299.9)] {
    let s = terrain.sample(x, z)
    probes.append("[\(num(terrain.height(x, z))),\(num(s.y)),\(num(s.nx)),\(num(s.ny)),\(num(s.nz))]")
}
line([("minY", num(terrain.minY)), ("maxY", num(terrain.maxY)), ("probes", "[" + probes.joined(separator: ",") + "]")])

let map = buildDuneSea(mode: mode, terrain: terrain, bots: 9)
line([
    ("spawns", "[" + map.spawns.map { "[\(num($0.pos.x)),\(num($0.pos.y)),\(num($0.pos.z)),\(num($0.yaw))]" }.joined(separator: ",") + "]"),
    ("homes", "[" + map.botHomes.map { "[\(num($0.0)),\(num($0.1))]" }.joined(separator: ",") + "]"),
    ("ceiling", num(map.ceiling)),
])

let world = World(map: map, seed: seed)
world.apply(Tuning())
world.events.removeAll()

let startYaw = world.player.yaw
var eventCount = 0
var hits = 0
var playerDamage = 0
let start = Date()
for i in 0..<ticks {
    // A fixed script: ski the whole time, weave, boost in spells, fire both weapons now and then.
    var cmd = UserCmd()
    let t = Double(i)
    cmd.ski = true
    cmd.forward = 1
    cmd.right = (i / 400) % 4 == 3 ? 1 : 0
    cmd.yaw = startYaw + 0.9 * sin(t * 0.004)
    cmd.pitch = 0.15 * sin(t * 0.01) - 0.05
    cmd.boost = (i / 240) % 3 == 1
    cmd.attack = i % 300 < 5
    cmd.pulse = i % 500 >= 100 && i % 500 < 260
    cmd.burst = i == 900
    world.step(cmd)
    for e in world.events {
        eventCount += 1
        switch e {
        case .hit: hits += 1
        case .playerDamage(let d, _, _, _): playerDamage += d
        default: break
        }
    }
    world.events.removeAll(keepingCapacity: true)

    if (i + 1) % every != 0 && i != ticks - 1 { continue }
    let p = world.player
    var bots: [String] = []
    for b in world.bots {
        bots.append("[\(num(b.pos.x)),\(num(b.pos.y)),\(num(b.pos.z)),\(num(b.health)),\(b.alive ? 1 : 0),\(b.prey),\(b.lives)]")
    }
    var active = 0
    for pr in world.projectiles where pr.active { active += 1 }
    line([
        ("tick", "\(world.tick)"),
        ("p", "[\(num(p.origin.x)),\(num(p.origin.y)),\(num(p.origin.z)),\(num(p.velocity.x)),\(num(p.velocity.y)),\(num(p.velocity.z))]"),
        ("energy", num(p.energy)),
        ("health", num(p.health)),
        ("maxHealth", num(p.maxHealth)),
        ("ground", p.onGround ? "1" : "0"),
        ("up", world.playerUp ? "1" : "0"),
        ("heat", num(p.heat)),
        ("lives", "\(p.lives)"),
        ("zone", num(world.zone.radius)),
        ("bots", "[" + bots.joined(separator: ",") + "]"),
        ("shots", "\(active)"),
        ("events", "\(eventCount)"),
        ("hits", "\(hits)"),
        ("hurt", "\(playerDamage)"),
        ("over", world.over ? "1" : "0"),
    ])
}
let seconds = Date().timeIntervalSince(start)
FileHandle.standardError.write(
    "\(ticks) ticks in \(String(format: "%.3f", seconds)) s (\(String(format: "%.1f", Double(ticks) / TICK_RATE / seconds))x real time)\n".data(using: .utf8)!)
