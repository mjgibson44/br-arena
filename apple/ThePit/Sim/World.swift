// The simulation: the player, the bots, and everyone's projectiles, advanced in fixed ticks from
// UserCmds. Nothing in here touches Metal, SwiftUI or wall-clock time.
//
// There are two ways to play it. In a deathmatch you come back at a spawn point whenever you are
// shot down, and so does everything else. In a battle royale everyone starts on the rim with a life
// to spare, the ground falls away from the outside in, and the last one left wins.

import Foundation

final class Player: GlideBody {
    var yaw = 0.0
    var pitch = 0.0
    /// Time until each weapon may fire again. Both are always to hand.
    var refire = [0.0, 0.0]
    var health = PLAYER_MAX_HEALTH
    /// The most health they can have just now: more than the usual after hurting other players, and
    /// back down towards it on being hurt.
    var maxHealth = PLAYER_MAX_HEALTH
    /// Simulation time of the last damage taken.
    var lastDamageTime = -100.0
    /// False once knocked out of a battle royale for good: a spectator from then on.
    var alive = true
    /// Shot down (or fallen) and waiting to come back, which happens at `respawnAt`.
    var down = false
    var respawnAt = 0.0
    /// Simulation time until which their shots do double damage (a pickup).
    var damageUntil = -1.0
    /// Battle royale: extra lives in hand.
    var lives = 0
    /// Simulation time at which the burst is ready again.
    var burstAt = 0.0
    /// How hot the repeater is, 0 (cold) to 1 (too hot to fire), and whether it has overheated.
    var heat = 0.0
    var overheated = false
}

final class Projectile {
    var id = 0
    var weapon = W_BLAST
    /// Who fired it: PLAYER, or the id of a bot.
    var owner = PLAYER
    var active = false
    /// Where it was fired from.
    var from = Vec3()
    var pos = Vec3()
    /// Position at the previous tick, for render interpolation.
    var prev = Vec3()
    var vel = Vec3()
    var age = 0.0
}

/// Something to pick up, fallen (or falling) from the sky.
final class Pickup {
    let id: Int
    var kind: PickupKind
    var active = false
    var pos = Vec3()
    /// Position at the previous tick, for render interpolation.
    var prev = Vec3()
    /// Still on its way down.
    var falling = true

    init(id: Int, kind: PickupKind) {
        self.id = id
        self.kind = kind
    }
}

struct WeaponStats {
    var shots = 0
    /// Shots that damaged at least one opponent.
    var hits = 0
    var damage = 0
    var kills = 0
}

/// The burst: a shove, all at once, the way the movement keys point (straight ahead with none held).
/// Whatever speed the body had against it is thrown away first: a burst the other way sends you the
/// other way. Returns whether it went off (it does nothing unless asked for and `ready`).
private func burstMove(_ b: GlideBody, _ cmd: UserCmd, _ ready: Bool) -> Bool {
    if !cmd.burst || !ready { return false }
    let f = cmd.forward == 0 && cmd.right == 0 ? 1 : cmd.forward
    let sy = sin(cmd.yaw)
    let cy = cos(cmd.yaw)
    let bx = -sy * f + cy * cmd.right
    let bz = -cy * f - sy * cmd.right
    var bl = hyp(bx, bz)
    if bl == 0 { bl = 1 }
    let ux = bx / bl
    let uz = bz / bl
    let along = b.velocity.x * ux + b.velocity.z * uz
    if along < 0 {
        b.velocity.x -= ux * along
        b.velocity.z -= uz * along
    }
    b.velocity.x += ux * BURST_SPEED
    b.velocity.z += uz * BURST_SPEED
    return true
}

/// How many bots close in on the player at once in a deathmatch, and from how far away anyone is hunted.
private let BOT_HUNTERS = 3
private let BOT_HUNT_RANGE = 700.0
/// Bots open fire inside this distance, given a clear line of sight...
private let BOT_RANGE = 280.0
/// ...which they check this often...
private let BOT_LOOK_INTERVAL = 0.12
/// ...and only after having had their prey in view for this long.
private let BOT_REACTION = 0.6
/// Nobody is shot at for this long after appearing.
private let SPAWN_GRACE = 2.5
/// Aim error (standard deviation, radians) of a perfect shot and of a hopeless one.
private let BOT_ERROR_BEST = (0.6 * Double.pi) / 180
private let BOT_ERROR_WORST = (7.5 * Double.pi) / 180
private let BOT_BURST = 5
private let BOT_BURST_SPACING = 0.13
/// A bot in a free-for-all keeps after whoever it has unless someone else is this much closer.
private let BOT_LOYALTY = 1.3

/// Battle royale: anyone this far below where the sand used to be is gone.
private let VOID_DEPTH = 50.0
/// Whoever hurt you within this long of your going over the edge gets the credit for it.
private let FALL_CREDIT_TIME = 8.0
/// Nobody comes back once there is less ground than this left to come back to.
private let LAST_GROUND = 30.0
/// Those knocked out watch the rest of the match from this far above the sand.
private let SPECTATOR_HEIGHT = 55.0

final class World {
    let map: MapData
    let mode: GameMode
    /// A battle royale: the ground goes, and lives are what bring you back.
    let royale: Bool
    /// The ground. In a battle royale it is this match's own, because it changes as the match goes on.
    let terrain: Heightfield
    let player = Player()
    /// Player origin at the previous tick, for render interpolation.
    var prevOrigin = Vec3()
    private(set) var projectiles: [Projectile] = []
    private(set) var bots: [Bot] = []
    /// What has fallen from the sky and not yet been taken.
    private(set) var pickups: [Pickup] = []
    /// When the next batch falls.
    var nextDropAt = 0.0
    /// Appended to as things happen; the presentation layer drains it.
    var events: [GameEvent] = []
    private(set) var stats = [WeaponStats](repeating: WeaponStats(), count: WEAPON_COUNT)
    /// Battle royale: where the edge of the ground is, and what it is doing.
    private(set) var zone = Zone()

    private(set) var tick = 0
    private(set) var time = 0.0
    private(set) var topSpeed = 0.0
    private(set) var deaths = 0
    /// The match is decided. In a battle royale the ground stops falling.
    private(set) var over = false
    /// Where the player finished (1 for the winner), or 0 while they are still in it.
    private(set) var place = 0
    /// Battle royale: the most spare lives anyone may hold just now. It falls as the ground goes.
    private(set) var lifeCap = ROYALE_MAX_LIVES

    /// This world's weapon definitions; safe to adjust at runtime.
    var weapons = WEAPONS
    /// Multiplier on all knockback the player receives.
    var knockbackScale = 1.0
    /// Multiplier on how fast the bots travel.
    var botSpeed = 1.0
    /// Bots hunt and fire on sight.
    var botsShoot = true
    /// 0...1: how well they aim.
    var botAccuracy = 0.5
    /// Hard bots: quicker to open fire, firing far more, and missing far less.
    var botHard = false
    /// Multiplier on the damage (and knockback) their shots do to the player.
    var botDamage = 0.4
    /// Health everyone gets back, per second.
    var healthRegen = HEALTH_REGEN_RATE
    /// Fraction of the damage done to another player that is added to the attacker's maximum health.
    var healthGain = MAX_HEALTH_GAIN
    /// How long the repeater fires before it overheats, and how long it then takes to cool.
    var pulseHeatTime = PULSE_HEAT_TIME
    var pulseCoolTime = PULSE_COOL_TIME
    /// Deathmatch: kills so far, by who made them (PLAYER, or a bot's id), and how many win it.
    private(set) var scores: [Int: Int] = [:]
    var scoreLimit = DEATHMATCH_SCORE
    /// Battle royale: how fast the ground's timetable runs.
    var zonePace = 1.0

    private let rng: Rng
    let glideEnv: GlideEnv
    private var nextProjectileId = 1
    /// When the player last appeared at a spawn point.
    private var playerSpawnTime = 0.0
    /// Who last hurt the player (other than themselves), when, and with what.
    private var playerHitBy = NOBODY
    private var playerHitTime = -100.0
    private var playerHitWeapon = W_BLAST

    /// Movement tuning. Fields may be changed at any time.
    var glide: GlideTuning {
        get { glideEnv.tuning }
        set { glideEnv.tuning = newValue }
    }

    init(map: MapData, seed: UInt32 = 1337) {
        self.map = map
        royale = map.royale != nil
        mode = royale ? .royale : .deathmatch
        if let r = map.royale {
            zone.rim = r.rim
            zone.close = r.close
            zone.curve = r.curve
        }
        let t = map.terrain
        terrain = royale ? Heightfield(sharing: t) : t
        rng = Rng(seed: seed)
        player.onGround = false
        glideEnv = GlideEnv(terrain: terrain, tuning: GlideTuning(), playRadius: map.playRadius, ceiling: map.ceiling)
        for (i, home) in map.botHomes.enumerated() {
            bots.append(Bot(id: i, homeX: home.0, homeZ: home.1, rng: rng, env: glideEnv))
        }
        nextDropAt = rng.range(DROP_INTERVAL_MIN, DROP_INTERVAL_MAX)
        if let r = map.royale {
            lineUp(r.ring)
        } else {
            respawnPlayer(0)
        }
    }

    /// The gameplay numbers that are the same for every match.
    func apply(_ t: Tuning) {
        var g = glide
        g.gravity = t.gravity
        g.boostUp = t.boostPower
        g.boostDrain = ENERGY_MAX / t.boostTime
        g.energyRegen = ENERGY_MAX / t.refillTime
        g.runSpeed = t.runSpeed
        g.skiPushSpeed = t.runSpeed
        g.skiTurn = t.carve
        g.airStrafeAccel = t.airStrafe
        glide = g
        knockbackScale = t.knockback
        botAccuracy = t.botAim
        botDamage = t.botDamage
        healthRegen = t.healthRegen
        healthGain = t.healthGain
        zonePace = t.zonePace
        weapons[W_BLAST].speed = t.blastSpeed
        weapons[W_BLAST].refire = t.blastRefire
        weapons[W_BLAST].splashRadius = t.blastSplash
        weapons[W_BLAST].inherit = t.inherit
        weapons[W_BLAST].range = t.blastRange
        weapons[W_BLAST].drop = t.blastDrop
        weapons[W_PULSE].speed = t.pulseSpeed
        weapons[W_PULSE].refire = t.pulseRefire
        weapons[W_PULSE].inherit = t.inherit
        weapons[W_PULSE].range = t.pulseRange
        weapons[W_PULSE].drop = t.pulseDrop
        pulseHeatTime = t.pulseHeat
        pulseCoolTime = t.pulseCool
    }

    func resetStats() {
        for i in stats.indices { stats[i] = WeaponStats() }
        topSpeed = 0
        deaths = 0
    }

    /// How many players (you and the bots) there are in all.
    var players: Int { bots.count + 1 }

    /// The player is in the world and on their feet: not knocked out, and not waiting to come back.
    var playerUp: Bool { player.alive && !player.down }

    /// Battle royale: how many have not been knocked out of the match.
    var standing: Int {
        var n = player.alive ? 1 : 0
        for t in bots where !t.out { n += 1 }
        return n
    }

    /// Kills so far in a deathmatch.
    func score(of id: Int) -> Int { scores[id] ?? 0 }

    /// Height of the eye (and of the muzzle) above the player's origin.
    var eyeHeight: Double { GLIDE_HOVER }

    /// Battle royale: everyone evenly spaced round the rim, facing in, with a life in hand.
    private func lineUp(_ ring: Double) {
        let n = bots.count + 1
        let turn = rng.range(0, Double.pi * 2)
        terrain.collapseRadius = zone.radius
        for i in 0..<n {
            let a = turn + (Double(i) / Double(n)) * Double.pi * 2
            let x = cos(a) * ring
            let z = sin(a) * ring
            if i == 0 {
                placePlayer(x, z, atan2(x, z))
            } else {
                let t = bots[i - 1]
                t.place(rng: rng, time: 0, env: glideEnv, at: (x, z))
                t.lives = ROYALE_START_LIVES
            }
        }
        player.lives = ROYALE_START_LIVES
    }

    /// Stand the player on the ground at (x, z), good as new.
    private func placePlayer(_ x: Double, _ z: Double, _ yaw: Double) {
        let p = player
        // The position only says where; the ground says how high.
        placeOnTerrain(p, terrain, x, z)
        prevOrigin = p.origin
        p.energy = ENERGY_MAX
        p.energyDelay = 0
        p.yaw = yaw
        p.pitch = 0
        p.maxHealth = PLAYER_MAX_HEALTH
        p.health = p.maxHealth
        p.lastDamageTime = -100
        p.alive = true
        p.down = false
        p.damageUntil = -1
        p.heat = 0
        p.overheated = false
        playerSpawnTime = time
        playerHitBy = NOBODY
        events.append(.respawn(yaw: yaw))
    }

    /// Move the player to a spawn point (a specific one, or a random one). Not in a battle royale,
    /// where lives are what bring you back.
    func respawnPlayer(_ index: Int = -1) {
        if royale { return }
        let spawns = map.spawns
        let p = player
        var pick = index >= 0 ? index % spawns.count : rng.int(spawns.count)
        if index < 0 && spawns.count > 1 {
            // Never the spawn nearest to where you are now: respawning should always take you
            // somewhere else, not put you back where you stand.
            var nearest = 0
            var best = Double.infinity
            for (i, sp) in spawns.enumerated() {
                let s = sp.pos
                let dx = s.x - p.origin.x
                let dy = s.y - p.origin.y
                let dz = s.z - p.origin.z
                let d = dx * dx + dy * dy + dz * dz
                if d < best {
                    best = d
                    nearest = i
                }
            }
            if pick == nearest { pick = (pick + 1 + rng.int(spawns.count - 1)) % spawns.count }
        }
        let sp = spawns[pick]
        placePlayer(sp.pos.x, sp.pos.z, sp.yaw)
    }

    /// The player's own movement for one tick: the burst, and the glide.
    private func movePlayer(_ cmd: UserCmd) {
        let p = player
        if burstMove(p, cmd, time >= p.burstAt) {
            p.burstAt = time + BURST_COOLDOWN
            events.append(.burst)
        }
        let input = GlideInput(forward: cmd.forward, right: cmd.right, yaw: cmd.yaw, ski: cmd.ski, boost: cmd.boost)
        let landed = glideMove(p, input, TICK_DT, glideEnv)
        if landed >= 0 { events.append(.land(speed: landed)) }
    }

    /// Advance the whole simulation by one fixed tick.
    func step(_ cmd: UserCmd) {
        let dt = TICK_DT
        let p = player

        // Remember where everything was, for interpolated rendering.
        prevOrigin = p.origin
        for pr in projectiles where pr.active { pr.prev = pr.pos }
        for t in bots { t.prev = t.pos }

        p.yaw = cmd.yaw
        p.pitch = cmd.pitch
        if p.down && p.alive && time >= p.respawnAt { revivePlayer() }
        if playerUp {
            movePlayer(cmd)
            // When you are flying, all of your speed counts.
            let speed = hyp(p.velocity.x, p.velocity.y, p.velocity.z)
            if speed > topSpeed { topSpeed = speed }
            updateGun(cmd, dt)
        }
        updateProjectiles(dt)

        if royale && !over {
            if zone.advance(dt * zonePace) { events.append(.zone) }
            terrain.collapseRadius = zone.radius
            // Fewer lives can be held as the match goes on: three, then two, then one.
            let third = min(2, Int((zone.progress * 3).rounded(.down)))
            let cap = ROYALE_MAX_LIVES - third
            if cap < lifeCap {
                lifeCap = cap
                if p.lives > cap { p.lives = cap }
                for t in bots where t.lives > cap { t.lives = cap }
                events.append(.lifeCap(cap: cap))
            }
        }

        let ctx = BotContext(dt: dt, time: time, rng: rng, speedScale: botSpeed, glide: glideEnv, safeRadius: safeRadius())
        if tick % 60 == 0 {
            if royale { choosePrey() } else { assignHunters() }
        }
        for t in bots {
            if !t.alive {
                if time >= t.respawnAt { reviveBot(t) }
                continue
            }
            if t.prey != NOBODY { followPrey(t) }
            updateBot(t, ctx)
            updateBotFire(t, dt)
        }

        if royale && !over { updateFalls() }
        updatePickups(dt)

        // Health comes back by itself, slowly, for every player.
        let heal = healthRegen * dt
        if heal > 0 {
            if playerUp && p.health < p.maxHealth { p.health = min(p.maxHealth, p.health + heal) }
            for t in bots where t.alive && t.health < t.maxHealth {
                t.health = min(t.maxHealth, t.health + heal)
            }
        }

        tick += 1
        time = Double(tick) * dt
    }

    // MARK: Weapons

    /// Both weapons are always to hand, each with its own cooldown: the blast on one button, the
    /// repeater on the other. The repeater also runs hot: every shot heats it, it cools whenever it
    /// is not firing, and if it gets all the way hot it shuts off until it is stone cold again.
    private func updateGun(_ cmd: UserCmd, _ dt: Double) {
        let p = player
        var pulsed = false
        for i in 0..<WEAPON_COUNT {
            if p.refire[i] > 0 { p.refire[i] -= dt }
            let held = i == W_BLAST ? cmd.attack : cmd.pulse && !p.overheated
            if !held {
                // No banking of unused time: only carry the remainder between consecutive shots so
                // sustained fire holds its exact rate.
                if p.refire[i] < 0 { p.refire[i] = 0 }
            } else if p.refire[i] <= 0 {
                let def = weapons[i]
                fire(def, cmd)
                p.refire[i] += def.refire
                if i == W_PULSE {
                    pulsed = true
                    p.heat += def.refire / pulseHeatTime
                    if p.heat >= 1 {
                        p.heat = 1
                        p.overheated = true
                    }
                }
            } else if i == W_PULSE {
                pulsed = true // between shots of a burst: still firing, not cooling
            }
        }
        if !pulsed && p.heat > 0 {
            p.heat -= dt / pulseCoolTime
            if p.heat <= 0 {
                p.heat = 0
                p.overheated = false
            }
        }
    }

    private func fire(_ def: WeaponDef, _ cmd: UserCmd) {
        let p = player
        // The eye is the centre of the orb.
        let eye = Vec3(p.origin.x, p.origin.y + eyeHeight, p.origin.z)
        let fwd = viewForward(yaw: cmd.yaw, pitch: cmd.pitch)

        // Shots come from the eye so they land exactly on the crosshair. They start a little way
        // out, unless the ground is closer than that.
        var start = Vec3.ma(eye, fwd, MUZZLE_FORWARD)
        let tr = terrain.traceRay(eye, start)
        if tr.fraction < 1 { start = tr.endpos }

        launch(def, PLAYER, start, fwd, p.velocity)
        stats[def.id].shots += 1
    }

    /// Put a projectile into the world. `velocity` is the shooter's own, part of which the shot may carry.
    private func launch(_ def: WeaponDef, _ owner: Int, _ from: Vec3, _ direction: Vec3, _ velocity: Vec3) {
        let pr: Projectile
        if let free = projectiles.first(where: { !$0.active }) {
            pr = free
        } else {
            pr = Projectile()
            projectiles.append(pr)
        }
        pr.id = nextProjectileId
        nextProjectileId += 1
        pr.weapon = def.id
        pr.owner = owner
        pr.active = true
        pr.age = 0
        pr.from = from
        pr.pos = from
        pr.prev = from
        // Carry some of the shooter's own velocity (see WeaponDef.inherit).
        let k = def.inherit
        pr.vel = Vec3(
            direction.x * def.speed + velocity.x * k,
            direction.y * def.speed + velocity.y * k,
            direction.z * def.speed + velocity.z * k)
        events.append(.fire(weapon: def.id, projId: pr.id, owner: owner, pos: from, dir: direction, vel: pr.vel))
    }

    // MARK: Bots

    private func living(_ id: Int) -> Bool {
        if id == PLAYER { return playerUp }
        return id >= 0 && id < bots.count && bots[id].alive
    }

    /// Give a bot someone new to go after (or nobody), and have it think again about where it is heading.
    private func setPrey(_ t: Bot, _ prey: Int) {
        if t.prey == prey { return }
        t.prey = prey
        t.hunting = prey != NOBODY
        t.sees = false
        t.sight = 0
        t.burst = 0
        t.retargetAt = time
    }

    /// Keep a hunting bot's idea of where its prey is up to date, and call it off if they are gone.
    private func followPrey(_ t: Bot) {
        if !living(t.prey) {
            setPrey(t, NOBODY)
        } else if t.prey == PLAYER {
            t.preyX = player.origin.x
            t.preyZ = player.origin.z
        } else {
            let q = bots[t.prey]
            t.preyX = q.pos.x
            t.preyZ = q.pos.z
        }
    }

    /// Deathmatch: the nearest few bots close in on the player; the rest go about their business.
    private func assignHunters() {
        let o = player.origin
        var near: [(t: Bot, d: Double)] = []
        for t in bots {
            let d = t.alive && playerUp && botsShoot ? hyp(t.pos.x - o.x, t.pos.z - o.z) : Double.infinity
            if d < BOT_HUNT_RANGE {
                near.append((t, d))
            } else {
                setPrey(t, NOBODY)
            }
        }
        near.sort { $0.d != $1.d ? $0.d < $1.d : $0.t.id < $1.t.id }
        for (i, e) in near.enumerated() { setPrey(e.t, i < BOT_HUNTERS ? PLAYER : NOBODY) }
    }

    /// Battle royale: every bot goes after whoever is nearest to it, the player or another bot.
    private func choosePrey() {
        let p = player
        for t in bots {
            if !t.alive { continue }
            if !botsShoot {
                setPrey(t, NOBODY)
                continue
            }
            var best = NOBODY
            var bestD = BOT_HUNT_RANGE
            var current = Double.infinity
            if playerUp {
                let d = hyp(p.origin.x - t.pos.x, p.origin.z - t.pos.z)
                if t.prey == PLAYER { current = d }
                if d < bestD {
                    bestD = d
                    best = PLAYER
                }
            }
            for q in bots {
                if q === t || !q.alive { continue }
                let d = hyp(q.pos.x - t.pos.x, q.pos.z - t.pos.z)
                if q.id == t.prey { current = d }
                if d < bestD {
                    bestD = d
                    best = q.id
                }
            }
            // Not forever changing its mind between two who are about as far away.
            if current < BOT_HUNT_RANGE && current < bestD * BOT_LOYALTY { best = t.prey }
            setPrey(t, best)
        }
    }

    /// A bot's trigger finger. It fires when it has had a clear view of its prey for a moment,
    /// choosing a weapon for the range, aiming where they will be if they carry on as they are, and
    /// missing by an amount that depends on how good it is.
    private func updateBotFire(_ t: Bot, _ dt: Double) {
        // Its repeater cools whenever it is not in the middle of a burst, as yours does when you let go.
        if t.burst <= 0 && t.heat > 0 {
            t.heat -= dt / pulseCoolTime
            if t.heat <= 0 {
                t.heat = 0
                t.overheated = false
            }
        }
        let hard = botHard
        // In a deathmatch any bot that can see the player has a go, whether or not it is one of the hunters.
        let prey = royale ? t.prey : (playerUp ? PLAYER : NOBODY)
        if !botsShoot || over || prey == NOBODY || !living(prey) {
            t.sees = false
            t.sight = 0
            t.burst = 0
            return
        }
        // Where the centre of their orb is, and how it is moving.
        let markPos: Vec3
        let markVel: Vec3
        let markGrounded: Bool
        let markSpawnTime: Double
        if prey == PLAYER {
            let p = player
            markPos = Vec3(p.origin.x, p.origin.y + GLIDE_HOVER, p.origin.z)
            markVel = p.velocity
            markGrounded = p.onGround
            markSpawnTime = playerSpawnTime
        } else {
            let q = bots[prey]
            markPos = q.pos
            markVel = q.vel
            markGrounded = q.body.onGround
            markSpawnTime = q.spawnTime
        }
        if time - markSpawnTime < SPAWN_GRACE || time - t.spawnTime < SPAWN_GRACE {
            t.sees = false
            t.sight = 0
            t.burst = 0
            return
        }
        let px = markPos.x
        let py = markPos.y
        let pz = markPos.z
        if time >= t.nextLook {
            t.nextLook = time + BOT_LOOK_INTERVAL
            let d = hyp(px - t.pos.x, py - t.pos.y, pz - t.pos.z)
            t.sees = d < BOT_RANGE && !terrain.rayBlocked(t.pos.x, t.pos.y, t.pos.z, px, py, pz)
        }
        if !t.sees {
            t.sight = 0
            t.burst = 0
            return
        }
        t.sight += dt
        if t.sight < (hard ? BOT_REACTION * 0.5 : BOT_REACTION) || time < t.nextShot { return }

        let dist = hyp(px - t.pos.x, py - t.pos.y, pz - t.pos.z)
        let altitude = py - GLIDE_HOVER - terrain.height(px, pz)
        // Blast at someone near the ground, where a miss still splashes, and the more readily the
        // closer they are; the repeater otherwise, in bursts.
        var weapon: Int
        if t.burst > 0 {
            weapon = W_PULSE
        } else if altitude < 5 {
            weapon = rng.next() < (dist < 100 ? 0.65 : dist < 170 ? 0.4 : 0.25) ? W_BLAST : W_PULSE
        } else {
            weapon = rng.next() < 0.12 ? W_BLAST : W_PULSE
        }
        // An overheated repeater is no use: the blast has to do until it has cooled.
        if weapon == W_PULSE && t.overheated {
            weapon = W_BLAST
            t.burst = 0
        }
        let def = weapons[weapon]

        // Where they will be when the shot arrives, if they carry on as they are.
        let body = t.body
        let relVel = Vec3(
            markVel.x - body.velocity.x * def.inherit,
            markVel.y - body.velocity.y * def.inherit,
            markVel.z - body.velocity.z * def.inherit)
        let (aim, flight) = leadTarget(from: t.pos, at: markPos, vel: relVel, speed: def.speed, drop: markGrounded ? 0 : glide.gravity)
        var aimAt = aim
        // Nobody ends up under the sand.
        let ground = terrain.height(aimAt.x, aimAt.z)
        if aimAt.y < ground + GLIDE_HOVER { aimAt.y = ground + GLIDE_HOVER }
        // The blast is aimed at the ground under them rather than at them.
        if weapon == W_BLAST && aimAt.y - ground < 5 { aimAt.y = ground + 0.3 }
        // ...and high enough to allow for how far the shot will fall on the way.
        aimAt.y += 0.5 * def.drop * flight * flight

        var dx = aimAt.x - t.pos.x
        var dy = aimAt.y - t.pos.y
        var dz = aimAt.z - t.pos.z
        var dl = hyp(dx, dy, dz)
        if dl == 0 { dl = 1 }
        dx /= dl
        dy /= dl
        dz /= dl
        // Miss by a little or a lot. The longer the shot takes to arrive, the more the guess about
        // where they will be is worth doubting.
        let sigma = (BOT_ERROR_BEST + (BOT_ERROR_WORST - BOT_ERROR_BEST) * (1 - botAccuracy)) * (1 + flight * 0.5) * (hard ? 0.35 : 1)
        let y0 = rng.next()
        let y1 = rng.next()
        let yaw = atan2(-dx, -dz) + (y0 + y1 - 1) * sigma
        let p0 = rng.next()
        let p1 = rng.next()
        let pitch = asin(dy < -1 ? -1 : dy > 1 ? 1 : dy) + (p0 + p1 - 1) * sigma
        let botFwd = viewForward(yaw: yaw, pitch: pitch)

        let start = Vec3.ma(t.pos, botFwd, t.radius + 0.4)
        launch(def, t.id, start, botFwd, body.velocity)

        if weapon == W_PULSE {
            if t.burst <= 0 { t.burst = hard ? BOT_BURST * 2 : BOT_BURST }
            t.burst -= 1
            t.heat += def.refire / pulseHeatTime
            if t.heat >= 1 {
                t.heat = 1
                t.overheated = true
                t.burst = 0
            }
            t.nextShot = time + (t.burst > 0 ? BOT_BURST_SPACING : rng.range(1.3, 2.2) * (hard ? 0.35 : 1))
        } else {
            t.nextShot = time + rng.range(1.6, 2.6) * (hard ? 0.55 : 1)
        }
    }

    /// Bring a dead bot back: where it belongs, or in a battle royale somewhere there is still ground.
    private func reviveBot(_ t: Bot) {
        if royale {
            let spot = safeSpot(t.id)
            t.place(rng: rng, time: time, env: glideEnv, at: spot)
        } else {
            t.place(rng: rng, time: time, env: glideEnv)
        }
        events.append(.botSpawn(botId: t.id))
    }

    // MARK: Projectiles

    private func updateProjectiles(_ dt: Double) {
        // (Nothing is launched while these are being advanced, so the list does not change under us.)
        for pr in projectiles where pr.active { advanceProjectile(pr, dt) }
    }

    /// One shot, one tick: on its way, or into something.
    private func advanceProjectile(_ pr: Projectile, _ dt: Double) {
        let bmin = map.boundsMin
        let bmax = map.boundsMax
        let p = player
        let def = weapons[pr.weapon]
        let mine = pr.owner == PLAYER
        pr.age += dt
        let pos = pr.pos
        if pr.age > def.lifetime || pos.x < bmin.x || pos.x > bmax.x || pos.y < bmin.y || pos.y > bmax.y || pos.z < bmin.z || pos.z > bmax.z {
            pr.active = false
            events.append(.projectileExpired(projId: pr.id))
            return
        }

        // Heavy shots fall as they go.
        if def.drop > 0 { pr.vel.y -= def.drop * dt }
        let end = Vec3.ma(pos, pr.vel, dt)
        let tr = terrain.traceRay(pos, end)
        var best = tr.fraction
        var hitBot: Bot?
        var hitPlayer = false
        var hitAt = Vec3()

        // Orbs are tested in their own frame of reference, so that one moving into a slow projectile
        // registers too. In a deathmatch a bot's shot passes through everything but the player; in a
        // battle royale it is every bot for itself.
        if mine || royale {
            for t in bots {
                if !t.alive || t.id == pr.owner { continue }
                let f = segmentSphere(pos, Vec3(end.x - t.vel.x * dt, end.y - t.vel.y * dt, end.z - t.vel.z * dt), t.pos, t.radius + def.hitRadius)
                if f >= 0 && f < best {
                    best = f
                    hitBot = t
                    hitAt = t.pos
                }
            }
        }
        if !mine && playerUp {
            let centre = Vec3(p.origin.x, p.origin.y + GLIDE_HOVER, p.origin.z)
            let v = p.velocity
            let f = segmentSphere(pos, Vec3(end.x - v.x * dt, end.y - v.y * dt, end.z - v.z * dt), centre, GLIDE_RADIUS + def.hitRadius)
            if f >= 0 && f < best {
                best = f
                hitBot = nil
                hitPlayer = true
                hitAt = centre
            }
        }

        if hitBot != nil || hitPlayer {
            let hitPos = Vec3(pos.x + (end.x - pos.x) * best, pos.y + (end.y - pos.y) * best, pos.z + (end.z - pos.z) * best)
            var (hitNormal, nl) = (hitPos - hitAt).normalized()
            if nl == 0 { hitNormal = (-pr.vel).normalized().0 }
            let dir = pr.vel.normalized().0
            pr.active = false
            pr.pos = hitPos
            // Announce the impact first: what follows may kill and move the player.
            events.append(.impact(weapon: def.id, projId: pr.id, owner: pr.owner, pos: hitPos, normal: hitNormal, direct: true))
            // The further a shot has come, the less it does.
            let reach = damageAt(def, hitPos.distance(to: pr.from))
            var damaged = false
            if let t = hitBot {
                damaged = damageBot(t, def.damage * reach, pr.owner, def.id, hitPos, false, dir)
            } else {
                let points = def.damage * reach * soften(pr.owner)
                knockPlayer(dir, points * def.knock)
                damagePlayer(points, pr.owner, def.id, pr.from)
            }
            if def.splashRadius > 0 { damaged = splash(hitPos, def, reach, pr.owner, pr.from, hitBot, hitPlayer) || damaged }
            if mine && damaged { stats[def.id].hits += 1 }
        } else if tr.fraction < 1 {
            let hitPos = tr.endpos
            pr.active = false
            pr.pos = hitPos
            events.append(.impact(weapon: def.id, projId: pr.id, owner: pr.owner, pos: hitPos, normal: tr.normal, direct: false))
            if def.splashRadius > 0 {
                let reach = damageAt(def, hitPos.distance(to: pr.from))
                if splash(hitPos, def, reach, pr.owner, pr.from, nil, false) && mine { stats[def.id].hits += 1 }
            }
        } else {
            pr.pos = end
        }
    }

    // MARK: Damage

    /// Bots do less than full damage to people (`botDamage`).
    private func soften(_ attacker: Int) -> Double {
        attacker >= 0 ? botDamage : 1
    }

    /// Hurting another player makes the one who did it a little hardier: their maximum health goes
    /// up by a small part of the damage. (Their health does not: it has to grow into the room, at
    /// the rate health comes back.)
    private func reward(_ attacker: Int, _ dmg: Double) {
        let gain = dmg * healthGain
        if gain <= 0 { return }
        if attacker == PLAYER {
            let p = player
            let cap = PLAYER_MAX_HEALTH + MAX_HEALTH_BONUS
            if p.alive && p.maxHealth < cap { p.maxHealth = min(cap, p.maxHealth + gain) }
        } else if attacker >= 0 {
            let t = bots[attacker]
            let cap = t.baseHealth + MAX_HEALTH_BONUS
            if t.alive && t.maxHealth < cap { t.maxHealth = min(cap, t.maxHealth + gain) }
        }
    }

    /// How many times the usual damage someone's shots do just now (a pickup doubles it for a while).
    private func power(_ attacker: Int) -> Double {
        let until = attacker == PLAYER ? player.damageUntil : attacker >= 0 ? bots[attacker].damageUntil : -1
        return time < until ? PICKUP_DAMAGE_FACTOR : 1
    }

    /// Returns true if the bot took damage. `attacker` is PLAYER or another bot's id.
    @discardableResult
    private func damageBot(_ t: Bot, _ amount: Double, _ attacker: Int, _ weapon: Int, _ at: Vec3, _ splash: Bool, _ pushDir: Vec3) -> Bool {
        if !t.alive { return false }
        let dmg = max(1, roundHalfUp(amount * power(attacker)))
        t.health -= dmg
        t.lastHitTime = time
        t.lastHitBy = attacker
        t.lastHitWeapon = weapon
        t.knock(pushDir, dmg * weapons[weapon].knock)
        if attacker == PLAYER { stats[weapon].damage += Int(dmg) }
        // A player, as far as the rules about health go: being hurt wears away whatever extra it had
        // earned, and earns the attacker a little.
        if t.maxHealth > t.baseHealth { t.maxHealth = max(t.baseHealth, t.maxHealth - dmg * MAX_HEALTH_LOSS) }
        reward(attacker, dmg)
        let killed = t.health <= 0
        events.append(.hit(weapon: weapon, botId: t.id, attacker: attacker, damage: Int(dmg), pos: at, killed: killed, splash: splash))
        if killed { downBot(t, attacker, false, weapon) }
        return true
    }

    /// Splash damage and knockback to everyone around an explosion: the bots it can hurt, and the
    /// player (for whom their own blast is what blast jumps are made of). `reach` is how much of its
    /// strength the shot had left when it landed. `struck` and `struckPlayer` say who took the
    /// direct hit, and so is left out. Returns true if any bot was damaged.
    private func splash(_ origin: Vec3, _ def: WeaponDef, _ reach: Double, _ attacker: Int, _ from: Vec3, _ struck: Bot?, _ struckPlayer: Bool) -> Bool {
        let radius = def.splashRadius
        var hitAny = false
        if attacker == PLAYER || royale {
            for t in bots {
                // (A bot's own blast leaves it alone: they are not that careful.)
                if !t.alive || t === struck || t.id == attacker { continue }
                let dx = t.pos.x - origin.x
                let dy = t.pos.y - origin.y
                let dz = t.pos.z - origin.z
                let centre = hyp(dx, dy, dz)
                let dist = max(0, centre - t.radius)
                if dist >= radius { continue }
                if terrain.rayBlocked(origin.x, origin.y, origin.z, t.pos.x, t.pos.y, t.pos.z) { continue }
                let points = def.splashDamage * reach * (1 - (1 - def.splashMin) * (dist / radius))
                let dir = centre > 1e-6 ? Vec3(dx / centre, dy / centre, dz / centre) : Vec3(0, 1, 0)
                if damageBot(t, points, attacker, def.id, t.pos, true, dir) { hitAny = true }
            }
        }

        // The player is an orb floating above their contact point.
        let p = player
        if struckPlayer || !playerUp { return hitAny }
        let o = p.origin
        let cx = o.x - origin.x
        let cy = o.y + GLIDE_HOVER - origin.y
        let cz = o.z - origin.z
        let centre = hyp(cx, cy, cz)
        let dist = max(0, centre - GLIDE_RADIUS)
        if dist >= radius || terrain.rayBlocked(origin.x, origin.y, origin.z, o.x, o.y + GLIDE_HOVER, o.z) { return hitAny }
        let points = def.splashDamage * reach * (1 - (1 - def.splashMin) * (dist / radius))
        let dir = centre > 1e-6 ? Vec3(cx / centre, cy / centre, cz / centre) : Vec3(0, 1, 0)
        if attacker == PLAYER {
            // Your own blast throws you at full strength and hurts at half.
            knockPlayer(dir, points * def.knock)
            damagePlayer(points * SELF_DAMAGE_SCALE, attacker, def.id, from)
        } else {
            let k = soften(attacker)
            knockPlayer(dir, points * k * def.knock)
            damagePlayer(points * k, attacker, def.id, from)
        }
        return hitAny
    }

    private func knockPlayer(_ pushDir: Vec3, _ points: Double) {
        let p = player
        let knock = min(points, 200)
        p.velocity = Vec3.ma(p.velocity, pushDir, knock * KNOCKBACK_PER_POINT * knockbackScale)
        p.jolted = true
    }

    private func damagePlayer(_ amount: Double, _ attacker: Int, _ weapon: Int, _ from: Vec3) {
        let p = player
        // (Once a match is decided there is nothing left to lose.)
        if !playerUp || over { return }
        // (Double damage is for other people: your own blast under your feet stays what it was.)
        let dmg = roundHalfUp(attacker == PLAYER ? amount : amount * power(attacker))
        if dmg <= 0 { return }
        p.health -= dmg
        p.lastDamageTime = time
        if p.maxHealth > PLAYER_MAX_HEALTH { p.maxHealth = max(PLAYER_MAX_HEALTH, p.maxHealth - dmg * MAX_HEALTH_LOSS) }
        if attacker != PLAYER {
            playerHitBy = attacker
            playerHitTime = time
            playerHitWeapon = weapon
            reward(attacker, dmg)
        }
        events.append(.playerDamage(damage: Int(dmg), attacker: attacker, weapon: weapon, from: from))
        if p.health <= 0 { downPlayer(attacker, false, weapon) }
    }

    // MARK: Deaths, lives and the edge of the world

    /// Battle royale: a kill puts a life in the bank, up to a few.
    private func awardLife(_ killer: Int) {
        if killer == PLAYER {
            let p = player
            if p.alive && p.lives < lifeCap { p.lives += 1 }
        } else if killer >= 0 {
            let t = bots[killer]
            if !t.out && t.lives < lifeCap { t.lives += 1 }
        }
    }

    /// A bot has been shot down, or (battle royale) has gone over the edge. `weapon` is what did it, or -1 for nothing.
    private func downBot(_ t: Bot, _ killer: Int, _ fell: Bool, _ weapon: Int) {
        t.alive = false
        t.health = 0
        if killer == PLAYER { stats[t.lastHitWeapon].kills += 1 }
        if killer != t.id { healKiller(killer) }
        if !royale {
            if killer != t.id { score(killer) }
            t.respawnAt = time + BOT_RESPAWN_DELAY
            return
        }
        if killer != t.id { awardLife(killer) }
        if t.lives > 0 && zone.radius > LAST_GROUND {
            t.lives -= 1
            t.respawnAt = time + RESPAWN_DELAY
        } else {
            t.lives = 0
            t.out = true
            t.respawnAt = Double.infinity
        }
        events.append(.kill(killer: killer, victim: t.id, fell: fell, weapon: weapon, eliminated: t.out))
        if t.out { checkOver() }
    }

    /// The player has been shot down, or has gone over the edge. `weapon` is what did it, or -1 for nothing.
    private func downPlayer(_ killer: Int, _ fell: Bool, _ weapon: Int) {
        let p = player
        deaths += 1
        p.velocity = Vec3()
        p.boosting = false
        p.skiing = false
        p.damageUntil = -1
        if killer != PLAYER { healKiller(killer) }
        if !royale {
            if killer != PLAYER { score(killer) }
            // Down, and back at a spawn point in a few seconds.
            p.down = true
            p.health = 0
            p.respawnAt = time + RESPAWN_DELAY
            events.append(.playerDeath(attacker: killer, fell: fell, eliminated: false))
            return
        }
        if killer != PLAYER { awardLife(killer) }
        let eliminated = p.lives <= 0 || zone.radius <= LAST_GROUND
        events.append(.kill(killer: killer, victim: PLAYER, fell: fell, weapon: weapon, eliminated: eliminated))
        events.append(.playerDeath(attacker: killer, fell: fell, eliminated: eliminated))
        if !eliminated {
            p.lives -= 1
            p.down = true
            p.health = 0
            p.respawnAt = time + RESPAWN_DELAY
            return
        }

        p.lives = 0
        spectate()
    }

    /// The player is out of the match: left hanging over what remains of the arena, to watch the rest of it.
    private func spectate() {
        let p = player
        p.alive = false
        p.down = false
        p.health = 0
        var x = p.origin.x
        var z = p.origin.z
        let r = hyp(x, z)
        let limit = zone.radius * 0.7
        if r > limit && r > 1e-6 {
            x *= limit / r
            z *= limit / r
        }
        p.origin = Vec3(x, terrain.built(x, z) + SPECTATOR_HEIGHT, z)
        prevOrigin = p.origin
        p.velocity = Vec3()
        p.onGround = false
        p.boosting = false
        p.skiing = false
        p.outOfBounds = false
        place = standing + 1
        events.append(.matchOver(won: false, place: place, of: players))
        checkOver()
    }

    /// Shooting someone down puts a little health back into whoever did it, up to their maximum.
    private func healKiller(_ killer: Int) {
        if killer == PLAYER {
            let p = player
            if playerUp { p.health = min(p.maxHealth, p.health + KILL_HEAL) }
            // A kill brings the burst straight back.
            p.burstAt = 0
        } else if killer >= 0 {
            let t = bots[killer]
            if t.alive { t.health = min(t.maxHealth, t.health + KILL_HEAL) }
        }
    }

    /// The wait is over: back on the ground, somewhere it is worth being.
    private func revivePlayer() {
        // You come back with the burst ready.
        player.burstAt = 0
        if !royale {
            player.down = false
            respawnPlayer()
        } else if zone.radius <= LAST_GROUND {
            // Nothing left to come back to: the life in hand is no use now.
            player.down = false
            player.lives = 0
            downPlayer(NOBODY, true, -1)
        } else {
            let spot = safeSpot(PLAYER)
            placePlayer(spot.0, spot.1, atan2(spot.0, spot.1))
        }
    }

    // MARK: Pickups

    /// Now and then a few things fall from the sky: fewer than there are players, so they are worth a fight.
    private func updatePickups(_ dt: Double) {
        let p = player
        if time >= nextDropAt && !over {
            nextDropAt = time + rng.range(DROP_INTERVAL_MIN, DROP_INTERVAL_MAX)
            let count = max(1, (royale ? standing : players) / PLAYERS_PER_DROP)
            let reach = safeRadius() * 0.7
            var health = 0
            var damage = 0
            if reach > 15 {
                for _ in 0..<count {
                    let kind: PickupKind = rng.next() < 0.5 ? .health : .damage
                    let a = rng.range(0, Double.pi * 2)
                    let r = rng.next().squareRoot() * reach
                    let pk: Pickup
                    if let free = pickups.first(where: { !$0.active }) {
                        pk = free
                    } else {
                        pk = Pickup(id: pickups.count, kind: kind)
                        pickups.append(pk)
                    }
                    pk.kind = kind
                    pk.active = true
                    pk.falling = true
                    let x = cos(a) * r
                    let z = sin(a) * r
                    pk.pos = Vec3(x, terrain.height(x, z) + DROP_HEIGHT, z)
                    pk.prev = pk.pos
                    if kind == .health { health += 1 } else { damage += 1 }
                }
                events.append(.drop(health: health, damage: damage))
            }
        }

        for pk in pickups {
            if !pk.active { continue }
            pk.prev = pk.pos
            // Down to just above the sand, and then wherever the sand goes.
            let rest = terrain.height(pk.pos.x, pk.pos.z) + DROP_HOVER
            if pk.falling {
                pk.pos.y -= DROP_FALL_SPEED * dt
                if pk.pos.y <= rest { pk.falling = false }
            }
            if !pk.falling { pk.pos.y = rest }
            if terrain.sunk(pk.pos.x, pk.pos.z) > VOID_DEPTH {
                // The ground it was lying on has gone, and it with it.
                pk.active = false
                continue
            }
            // Whoever gets to it first has it.
            var who = NOBODY
            var best = PICKUP_REACH
            if playerUp {
                let d = hyp(p.origin.x - pk.pos.x, p.origin.y + GLIDE_HOVER - pk.pos.y, p.origin.z - pk.pos.z)
                if d < best {
                    best = d
                    who = PLAYER
                }
            }
            for t in bots where t.alive {
                let d = hyp(t.pos.x - pk.pos.x, t.pos.y - pk.pos.y, t.pos.z - pk.pos.z)
                if d < best {
                    best = d
                    who = t.id
                }
            }
            if who == NOBODY { continue }
            pk.active = false
            if who == PLAYER {
                if pk.kind == .health {
                    p.maxHealth += PICKUP_HEALTH
                    p.health += PICKUP_HEALTH
                } else {
                    p.damageUntil = time + PICKUP_DAMAGE_TIME
                }
            } else {
                let t = bots[who]
                if pk.kind == .health {
                    t.maxHealth += PICKUP_HEALTH
                    t.health += PICKUP_HEALTH
                } else {
                    t.damageUntil = time + PICKUP_DAMAGE_TIME
                }
            }
            events.append(.pickup(kind: pk.kind, who: who, pos: pk.pos))
        }

        // Bots go out of their way for one that is close.
        if tick % 30 == 0 {
            for t in bots where t.alive {
                t.seek = false
                var near = 260.0
                for pk in pickups where pk.active {
                    let d = hyp(pk.pos.x - t.pos.x, pk.pos.z - t.pos.z)
                    if d < near {
                        near = d
                        t.seek = true
                        t.seekX = pk.pos.x
                        t.seekZ = pk.pos.z
                    }
                }
            }
        }
    }

    // MARK: How it ends

    /// Deathmatch: a kill for `id`. The first to the limit ends the match.
    private func score(_ id: Int) {
        if over || id == NOBODY { return }
        let n = (scores[id] ?? 0) + 1
        scores[id] = n
        if n < scoreLimit { return }
        over = true
        let mine = scores[PLAYER] ?? 0
        var p = 1
        for t in bots where (scores[t.id] ?? 0) > mine { p += 1 }
        place = p
        events.append(.matchOver(won: id == PLAYER, place: place, of: players))
    }

    /// Battle royale: is there only one left?
    private func checkOver() {
        if over || standing > 1 { return }
        over = true
        if player.alive {
            place = 1
            events.append(.matchOver(won: true, place: 1, of: players))
        }
    }

    /// Has someone whose contact point is at `o` dropped into the hole where the ground used to be?
    private func fallen(_ o: Vec3) -> Bool {
        terrain.sunk(o.x, o.z) > VOID_DEPTH && o.y < terrain.built(o.x, o.z) - VOID_DEPTH
    }

    /// Battle royale: anyone who has gone over the edge and far enough down is lost.
    private func updateFalls() {
        let p = player
        if playerUp && fallen(p.origin) {
            // Knocked over by someone not long since: theirs, and so is the weapon that did it.
            let pushed = time - playerHitTime < FALL_CREDIT_TIME
            downPlayer(pushed ? playerHitBy : NOBODY, true, pushed ? playerHitWeapon : -1)
        }
        for t in bots where t.alive && fallen(t.body.origin) {
            let pushed = time - t.lastHitTime < FALL_CREDIT_TIME
            downBot(t, pushed ? t.lastHitBy : NOBODY, true, pushed ? t.lastHitWeapon : -1)
        }
    }

    /// How far from the centre the ground can be trusted: all of the play area in a deathmatch; in
    /// a battle royale, what will still be there for a while yet. Bots keep inside it, and it is
    /// where anyone reappears.
    func safeRadius() -> Double {
        let limit = map.playRadius
        if !royale { return limit }
        // The edge never stops coming: keep a margin that is worth a good few seconds of it.
        let r = zone.radius
        return min(limit, max(0, r - 45), r * 0.82)
    }

    /// Battle royale: somewhere to come back to: just inside the edge, and as far from everyone
    /// else as a few tries can find.
    private func safeSpot(_ who: Int) -> (Double, Double) {
        let p = player
        // Out near the edge, with the drop at your back: nobody can easily be behind you there.
        // (Far enough in that the edge is not on you at once.)
        let outer = min(map.playRadius - 20, zone.radius)
        var best = -1.0
        var spot = (0.0, 0.0)
        for _ in 0..<6 {
            let a = rng.range(0, Double.pi * 2)
            let r = max(0, outer - rng.range(45, 75))
            let x = cos(a) * r
            let z = sin(a) * r
            var nearest = 1e9
            if who != PLAYER && playerUp { nearest = hyp(p.origin.x - x, p.origin.z - z) }
            for t in bots {
                if !t.alive || t.id == who { continue }
                let d = hyp(t.pos.x - x, t.pos.z - z)
                if d < nearest { nearest = d }
            }
            if nearest > best {
                best = nearest
                spot = (x, z)
            }
        }
        return spot
    }
}
