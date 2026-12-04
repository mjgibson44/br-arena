// The numbers the game is made of, and the small types everything shares.
// Distances are in metres, times in seconds.

import Foundation

/// Fixed simulation rate. Rendering interpolates between ticks.
let TICK_RATE = 120.0
let TICK_DT = 1.0 / TICK_RATE

// MARK: Movement

/// Ground flatter than this (normal.y) can be stood on.
let MIN_WALK_NORMAL = 0.7
/// How far above the ground the centre of a player's orb, and so their eye, floats.
let GLIDE_HOVER = 2.0
/// Radius of a player's orb: what shots have to hit, for you and for the bots alike.
let GLIDE_RADIUS = 1.6
let ENERGY_MAX = 100.0

struct GlideTuning {
    var gravity = 28.0
    /// Top speed under your own power when not skiing.
    var runSpeed = 22.5
    var groundAccel = 110.0
    /// Friction when touching the ground without skiing.
    var groundFriction = 3.75
    /// While skiing you can push yourself along up to this speed...
    var skiPushSpeed = 22.5
    /// ...briskly on the flat or downhill...
    var skiStartAccel = 47.0
    /// ...but only this hard against a slope: speed comes from the hills.
    var skiAccel = 4.4
    /// Carving: sideways acceleration that turns you without costing speed.
    var skiTurn = 32.0
    /// Deceleration from steering against your direction of travel while skiing.
    var skiBrake = 6.25
    var airPushSpeed = 10.0
    var airAccel = 12.5
    /// Air strafing, as in Quake: pushed towards where you steer whenever your speed that way is under this...
    var airStrafeSpeed = 1.9
    /// ...this hard.
    var airStrafeAccel = 110.0
    /// Booster: upward acceleration. It has to beat gravity to lift you.
    var boostUp = 47.0
    /// Full lift within `boostNear` metres of the ground, down to `boostHigh` times gravity by `boostFar`.
    var boostNear = 3.0
    var boostFar = 14.0
    var boostHigh = 0.5
    var boostLateral = 20.0
    var boostLateralMaxSpeed = 37.5
    /// Energy per second the booster burns, out of ENERGY_MAX.
    var boostDrain = 33.0
    var energyRegen = 15.0
    var energyRegenDelay = 0.35
    /// Energy needed to light the booster from cold.
    var boostMinEnergy = 6.0
    /// Quadratic drag: deceleration = drag * speed^2.
    var drag = 0.00012
}

// MARK: Damage and health

/// What every player starts with, and what their maximum settles back to.
let PLAYER_MAX_HEALTH = 200.0
/// Velocity (m/s) added per point of knockback.
let KNOCKBACK_PER_POINT = 0.1953125
let SELF_DAMAGE_SCALE = 0.5
/// Health comes back all the time, but only at a trickle (points per second).
let HEALTH_REGEN_RATE = 1.0
/// Hurting another player raises your maximum health by this fraction of the damage done...
let MAX_HEALTH_GAIN = 0.05
/// ...to at most this much over the usual maximum...
let MAX_HEALTH_BONUS = 100.0
/// ...and being hurt yourself takes it back down, by this fraction of the damage taken.
let MAX_HEALTH_LOSS = 0.25

// MARK: Battle royale

/// Extra lives everyone starts a match with, and the most that can be banked.
let ROYALE_START_LIVES = 1
let ROYALE_MAX_LIVES = 3

// MARK: The repeater's heat

/// Held down, the repeater fires for this long before it overheats...
let PULSE_HEAT_TIME = 3.0
/// ...and then will not fire at all until it has cooled right down, which takes this long.
let PULSE_COOL_TIME = 4.0

// MARK: The burst

/// A shove in whatever direction you are steering: this much speed, at once...
let BURST_SPEED = 40.0
/// ...and then this long before the next.
let BURST_COOLDOWN = 15.0
/// Deathmatch: the first to this many kills wins.
let DEATHMATCH_SCORE = 20

/// Projectiles start this far in front of the eye.
let MUZZLE_FORWARD = 0.4375

// MARK: Pickups

/// A batch falls from the sky this often (seconds, somewhere between the two)...
let DROP_INTERVAL_MIN = 90.0
let DROP_INTERVAL_MAX = 120.0
/// ...of one pickup for every this many players still in it (at least one).
let PLAYERS_PER_DROP = 4
/// They appear this far up and come down at this speed, to hang this far above the sand.
let DROP_HEIGHT = 320.0
let DROP_FALL_SPEED = 32.0
let DROP_HOVER = 2.5
/// Getting this close to one takes it.
let PICKUP_REACH = 5.0
let PICKUP_HEALTH = 100.0
let PICKUP_DAMAGE_FACTOR = 2.0
let PICKUP_DAMAGE_TIME = 15.0
/// Shooting someone down gives the killer this much health back, up to their maximum.
let KILL_HEAL = 75.0
/// How long anyone shot down waits before coming back.
let RESPAWN_DELAY = 5.0
/// A bot shot down in a deathmatch is back this soon.
let BOT_RESPAWN_DELAY = 1.6

// MARK: Who and what

let W_BLAST = 0
let W_PULSE = 1
let WEAPON_COUNT = 2

/// In place of a bot's id: the player fired this shot, or did this damage.
let PLAYER = -1
/// In place of either: nobody did (the ground gave way, say).
let NOBODY = -2

enum PickupKind {
    /// Raises maximum health by a hundred, and fills it.
    case health
    /// Double damage for a while.
    case damage
}

enum GameMode: String, CaseIterable {
    /// The open arena: bots, and you come back whenever you are shot down. First to 20 kills.
    case deathmatch
    /// Everyone starts on the rim, the ground falls away from the outside in, last one standing wins.
    case royale

    var title: String {
        switch self {
        case .deathmatch: return "Deathmatch"
        case .royale: return "Solo Royale"
        }
    }
}

/// One tick of player input: the only thing that drives the player's simulation.
struct UserCmd {
    /// -1...1, positive is forwards.
    var forward = 0.0
    /// -1...1, positive is to the right.
    var right = 0.0
    /// Slide over the ground with no friction. (When playing, always.)
    var ski = false
    var boost = false
    /// Fire the blast orb.
    var attack = false
    /// Fire the pulse repeater.
    var pulse = false
    /// The burst: a shove in the direction being steered (straight ahead if none).
    var burst = false
    /// View angles in radians.
    var yaw = 0.0
    var pitch = 0.0
}

struct SpawnPoint {
    var pos: Vec3
    var yaw: Double
}

/// The simulation reports what happened; rendering, audio and the HUD react.
enum GameEvent {
    case land(speed: Double)
    case fire(weapon: Int, projId: Int, owner: Int, pos: Vec3, dir: Vec3, vel: Vec3)
    /// `direct`: hit an orb (a bot, or the player) rather than the ground.
    case impact(weapon: Int, projId: Int, owner: Int, pos: Vec3, normal: Vec3, direct: Bool)
    case projectileExpired(projId: Int)
    /// A bot was hurt. `attacker` is PLAYER or another bot's id.
    case hit(weapon: Int, botId: Int, attacker: Int, damage: Int, pos: Vec3, killed: Bool, splash: Bool)
    case botSpawn(botId: Int)
    case playerDamage(damage: Int, attacker: Int, weapon: Int, from: Vec3)
    /// `attacker`: PLAYER (your own blast), a bot's id, or NOBODY.
    case playerDeath(attacker: Int, fell: Bool, eliminated: Bool)
    case respawn(yaw: Double)
    case burst
    /// Battle royale: somebody was shot down or fell. `weapon` is -1 when nothing did it: the ground simply went.
    case kill(killer: Int, victim: Int, fell: Bool, weapon: Int, eliminated: Bool)
    /// Things to pick up have started to fall from the sky: how many of each.
    case drop(health: Int, damage: Int)
    case pickup(kind: PickupKind, who: Int, pos: Vec3)
    /// The ground has started to fall away.
    case zone
    /// The most spare lives anyone may hold has dropped.
    case lifeCap(cap: Int)
    /// The player's match is decided.
    case matchOver(won: Bool, place: Int, of: Int)
}

// MARK: Weapons

struct WeaponDef {
    var id: Int
    var name: String
    /// Seconds between shots.
    var refire: Double
    /// Projectile speed, m/s.
    var speed: Double
    /// Damage on a direct hit.
    var damage: Double
    /// Splash damage at the centre, falling off linearly to `splashMin` times that at `splashRadius`.
    var splashDamage: Double
    var splashRadius: Double
    var splashMin: Double
    /// How hard its damage shoves: a multiplier on the knockback each point of damage gives.
    var knock: Double
    /// Projectile radius when testing against players. The ground is always tested with a point.
    var hitRadius: Double
    /// Seconds before an unexploded projectile is removed.
    var lifetime: Double
    /// Fraction of the shooter's velocity added to the projectile.
    var inherit: Double
    /// Full damage out to this distance from where it was fired, then less with every metre...
    var range: Double
    /// ...down to this fraction of it at FALLOFF_SPAN times that distance, and beyond.
    var minDamage: Double
    /// How fast a shot falls (m/s^2).
    var drop: Double
}

/// Damage has finished falling off at this many times a weapon's full-damage range.
let FALLOFF_SPAN = 3.0

/// The fraction of its damage a shot still does after travelling `distance` metres.
func damageAt(_ def: WeaponDef, _ distance: Double) -> Double {
    if distance <= def.range { return 1 }
    let k = (distance - def.range) / (def.range * (FALLOFF_SPAN - 1))
    return k >= 1 ? def.minDamage : 1 - (1 - def.minDamage) * k
}

/// Stock weapon definitions. Each World takes its own copy.
let WEAPONS: [WeaponDef] = [
    // A heavy ball of light that falls as it flies and bursts with a big splash.
    WeaponDef(
        id: W_BLAST, name: "Blast Orb", refire: 1.0, speed: 150, damage: 66, splashDamage: 66, splashRadius: 10, splashMin: 0.2,
        knock: 1.5, hitRadius: 0.3, lifetime: 8, inherit: 0.5, range: 140, minDamage: 0.4, drop: 18),
    // A rapid stream of small, quick orbs that fall away fast: rewards tracking, up close.
    WeaponDef(
        id: W_PULSE, name: "Pulse Repeater", refire: 0.1, speed: 200, damage: 10, splashDamage: 0, splashRadius: 0, splashMin: 0,
        knock: 1, hitRadius: 0.25, lifetime: 3, inherit: 0.5, range: 60, minDamage: 0.3, drop: 40),
]

// MARK: Tuning

/// The gameplay numbers that are the same for every match. (Movement's own are in GlideTuning.)
struct Tuning {
    var gravity = 28.0
    var boostPower = 47.0
    /// Seconds of continuous boost in a full tank, and seconds to refill an empty one.
    var boostTime = 3.0
    var refillTime = 6.5
    var runSpeed = 22.5
    var carve = 32.0
    var airStrafe = 110.0
    var knockback = 1.0
    var blastSpeed = 150.0
    var blastRefire = 1.0
    var blastSplash = 10.0
    var blastDrop = 18.0
    var pulseSpeed = 200.0
    var pulseRefire = 0.1
    var pulseDrop = 40.0
    var pulseHeat = 3.0
    var pulseCool = 4.0
    var inherit = 0.5
    /// 0...1: how well the bots aim, and a multiplier on the damage their shots do to you.
    var botAim = 0.5
    var botDamage = 0.4
    var blastRange = 140.0
    var pulseRange = 60.0
    var healthRegen = 1.0
    var healthGain = 0.05
    /// Battle royale: how many bots you are up against, and how fast the ground goes.
    var royaleBots = 9
    var zonePace = 1.0
}
