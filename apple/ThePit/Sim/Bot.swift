// The other orbs in the world: bots that ski and boost over the terrain with the same movement code
// as the player, so they move the way an opponent would. A bot is a player in every way that
// matters: it has a player's health, it goes after whoever the world tells it to (its `prey`), and
// in a battle royale it has lives to lose.

import Foundation

final class Bot {
    let id: Int
    let radius = GLIDE_RADIUS
    /// What its health starts at, and settles back to.
    let baseHealth = PLAYER_MAX_HEALTH
    /// Where it first appears.
    let homeX: Double
    let homeZ: Double

    var maxHealth = PLAYER_MAX_HEALTH
    var health = PLAYER_MAX_HEALTH
    var alive = true
    /// Simulation time at which a dead bot comes back.
    var respawnAt = 0.0
    /// Simulation time it last (re)spawned, for the spawn-in effect.
    var spawnTime = 0.0
    /// When it was last hurt, who by (PLAYER, a bot's id, or NOBODY) and what with.
    var lastHitTime = -100.0
    var lastHitBy = NOBODY
    var lastHitWeapon = W_BLAST
    /// Battle royale: extra lives in hand, and whether it has been knocked out for good.
    var lives = 0
    var out = false
    /// Simulation time until which its shots do double damage (a pickup).
    var damageUntil = -1.0
    /// Something worth going out of its way for, and where.
    var seek = false
    var seekX = 0.0
    var seekZ = 0.0
    /// The centre of its orb.
    var pos = Vec3()
    /// Position at the previous tick, for render interpolation.
    var prev = Vec3()
    var vel = Vec3()

    /// Where it is currently heading.
    var wander = Vec3()
    var phase: Double
    /// Its physical body, and what its "fingers" are doing.
    let body = GlideBody()
    var input = GlideInput(forward: 1, right: 0, yaw: 0, ski: true, boost: false)
    var retargetAt = 0.0

    // --- fighting (the world decides who and when) ---
    /// Who it is after: PLAYER, another bot's id, or NOBODY.
    var prey = NOBODY
    /// Where they are, kept up to date by the world while it is after someone.
    var preyX = 0.0
    var preyZ = 0.0
    /// Closing in on its prey rather than wandering.
    var hunting = false
    /// Had a clear line to its prey the last time it looked, and when it will look again.
    var sees = false
    var nextLook = 0.0
    /// Seconds it has had its prey in sight without a break.
    var sight = 0.0
    var nextShot = 0.0
    /// Shots left in the current pulse burst.
    var burst = 0
    /// How hot its repeater is (0 to 1), and whether it has overheated and is cooling off.
    var heat = 0.0
    var overheated = false

    init(id: Int, homeX: Double, homeZ: Double, rng: Rng, env: GlideEnv) {
        self.id = id
        self.homeX = homeX
        self.homeZ = homeZ
        phase = rng.range(0, Double.pi * 2)
        body.onGround = false
        place(rng: rng, time: 0, env: env)
    }

    /// Put the bot at a fresh starting state (initial spawn and respawn). It appears at (x, z) if
    /// that is given; otherwise at its home the first time and somewhere in the middle of the map
    /// after that.
    func place(rng: Rng, time: Double, env: GlideEnv, at: (Double, Double)? = nil) {
        maxHealth = baseHealth
        health = maxHealth
        alive = true
        spawnTime = time
        lastHitBy = NOBODY
        damageUntil = -1
        seek = false
        vel = Vec3()
        var sx = homeX
        var sz = homeZ
        if let at {
            sx = at.0
            sz = at.1
        } else if time > 0 {
            let a = rng.range(0, Double.pi * 2)
            let r = rng.next().squareRoot() * env.playRadius * 0.6
            sx = cos(a) * r
            sz = sin(a) * r
        }
        placeOnTerrain(body, env.terrain, sx, sz)
        body.energy = ENERGY_MAX
        body.energyDelay = 0
        // It decides where to go on its first tick.
        wander = Vec3(sx, 0, sz)
        retargetAt = time
        prey = NOBODY
        hunting = false
        sees = false
        sight = 0
        burst = 0
        heat = 0
        overheated = false
        nextLook = time
        nextShot = time
        input.boost = false
        pos = Vec3(body.origin.x, body.origin.y + GLIDE_HOVER, body.origin.z)
        prev = pos
    }

    /// Shove the bot (explosions).
    func knock(_ dir: Vec3, _ points: Double) {
        body.velocity = Vec3.ma(body.velocity, dir, points * KNOCKBACK_PER_POINT)
        body.jolted = true
    }
}

/// Bots hold themselves to about this speed (scaled by the bot-speed setting).
private let SKIER_CRUISE_SPEED = 32.0
/// How hard a bot can slow itself on the ground by feathering its skis (m/s^2).
private let SKIER_FEATHER = 14.0

/// What a bot needs to know about the world to move for one tick.
struct BotContext {
    var dt: Double
    var time: Double
    var rng: Rng
    /// Multiplier on how fast bots travel.
    var speedScale: Double
    var glide: GlideEnv
    /// Bots keep within this distance of the centre of the map: the play area, or in a battle
    /// royale the ground that is not about to fall away.
    var safeRadius: Double
}

/// Pick somewhere new for a bot to head for, and when to think again: a point near its prey if it
/// is hunting, otherwise anywhere at all.
private func pickGoal(_ t: Bot, _ ctx: BotContext) {
    let rng = ctx.rng
    let a = rng.range(0, Double.pi * 2)
    if t.hunting {
        // Not straight at them: somewhere on a ring around them, to pass by and come round again.
        let r = rng.range(45, 120)
        var x = t.preyX + cos(a) * r
        var z = t.preyZ + sin(a) * r
        let d = hyp(x, z)
        let limit = ctx.safeRadius * 0.9
        if d > limit {
            x *= limit / d
            z *= limit / d
        }
        t.wander.x = x
        t.wander.z = z
        t.retargetAt = ctx.time + rng.range(3, 6)
    } else {
        let r = rng.next().squareRoot() * ctx.safeRadius * 0.72
        t.wander.x = cos(a) * r
        t.wander.z = sin(a) * r
        t.retargetAt = ctx.time + rng.range(8, 18)
    }
}

/// Advance one living bot by a tick: head for a wandering goal with the ski key held, and spend
/// booster energy on climbs and whenever it has lost its speed. Crude, but it produces the long arcs
/// over crests that make these worth fighting.
func updateBot(_ t: Bot, _ ctx: BotContext) {
    let glide = ctx.glide
    let b = t.body
    let o = b.origin
    var v = b.velocity

    var gx = t.wander.x - o.x
    var gz = t.wander.z - o.z
    var gd = hyp(gx, gz)
    // (The last test only ever passes in a battle royale: where it was heading is about to fall away.)
    let safe = ctx.safeRadius
    if gd < (t.hunting ? 25 : 50) || ctx.time >= t.retargetAt || t.wander.x * t.wander.x + t.wander.z * t.wander.z > safe * safe {
        pickGoal(t, ctx)
        gx = t.wander.x - o.x
        gz = t.wander.z - o.z
        gd = hyp(gx, gz)
        if gd == 0 { gd = 1 }
    }
    if t.seek {
        // Something has fallen from the sky nearby: straight for it, whatever else was planned.
        gx = t.seekX - o.x
        gz = t.seekZ - o.z
        gd = hyp(gx, gz)
        if gd == 0 { gd = 1 }
    }
    gx /= gd
    gz /= gd

    let speed = hyp(v.x, v.z)
    // With little ground left there is no room for a long run-up.
    let cruise = SKIER_CRUISE_SPEED * ctx.speedScale * min(1, max(0.3, safe / 90))
    // The ground under it has given way: nothing matters but getting back over solid sand.
    let falling = glide.terrain.sunk(o.x, o.z) > 0
    // Is the ground ahead rising? Look a second or so down the line of travel.
    let look = max(20, speed * 0.9)
    let hx = speed > 2 ? v.x / speed : gx
    let hz = speed > 2 ? v.z / speed : gz
    let uphill = glide.terrain.height(o.x + hx * look, o.z + hz * look) - glide.terrain.height(o.x, o.z) > look * 0.12

    if falling {
        t.input.boost = b.energy > 0
    } else if t.input.boost {
        // Burning: stop when nearly dry, or once over the top and coasting.
        if b.energy < 8 || (!uphill && v.y > 5) || speed > cruise { t.input.boost = false }
    } else if b.energy > 65 && speed < cruise && (uphill || speed < 10) {
        t.input.boost = true
    }
    if speed > cruise * 1.15 && !falling {
        // Going too fast for its brief: steer against its own travel, which brakes, and on the
        // ground feather the skis (a player does that by letting go of the ski key for an instant,
        // which bites much harder).
        t.input.yaw = atan2(-hx, -hz)
        t.input.forward = -1
        if b.onGround {
            let sp = hyp(v.x, v.y, v.z)
            let k = max(0, 1 - (SKIER_FEATHER * ctx.dt) / sp)
            v.x *= k
            v.y *= k
            v.z *= k
            b.velocity = v
        }
    } else {
        // Otherwise carve towards the goal, pushing only while below cruising speed.
        t.input.yaw = atan2(-gx, -gz)
        t.input.forward = 1
    }

    glideMove(b, t.input, ctx.dt, glide)
    t.pos = Vec3(b.origin.x, b.origin.y + GLIDE_HOVER, b.origin.z)
    t.vel = b.velocity
}
