// The heads-up display: what it knows and when it changes. Nothing in here draws; HudView reads
// this every frame and paints it.
//
// One of these lives for as long as the game does. The game loop tells it what happened (a hit, a
// kill, a new match) and calls `update` once a frame; everything that moves on the HUD is timed
// against the clock that `update` advances, so a paused game has a still HUD.
//
// Main thread only.

import CoreGraphics
import Foundation

// MARK: What the game hands over

/// What the HUD takes from the player's settings.
struct HudSettings: Equatable {
    enum CrosshairStyle: String, CaseIterable {
        case cross, dot, circle
    }

    var crosshairStyle: CrosshairStyle = .cross
    /// 0xRRGGBB.
    var crosshairColor: UInt32 = 0x7dff8a
    /// 0.5 to 2.5.
    var crosshairSize = 1.0
    var showFps = false
    /// The kill feed without its slam, its sweep of light and its pops: lines just appear, and fade.
    /// (It is drawn that way in any case when the system's own Reduce Motion setting is on.)
    var reduceMotion = false
}

/// Who a line of the kill feed is about: `you` did it, it was done to `me`, or it put somebody `out`.
enum HudTone {
    case none, you, me, out
}

/// One line of the kill feed: who got whom, and with what.
struct FeedKill {
    /// Who did it; nil when nobody did, or they did it to themselves.
    var killer: String?
    var victim: String
    /// Each one's own colour (display rgb, 0...1) and shape (an index into SHAPE_NAMES, or -1 for a
    /// plain circle: you).
    var killerColor: (r: Double, g: Double, b: Double)
    var victimColor: (r: Double, g: Double, b: Double)
    var killerShape = -1
    var victimShape = -1
    /// What did it: W_BLAST or W_PULSE, or -1 for nothing at all.
    var weapon: Int
    /// Over the edge, rather than shot down.
    var fell: Bool
    /// Their own blast.
    var isSelf: Bool
    /// That was their last life.
    var eliminated: Bool
    /// `.you` did it, or it was done to you (`.me`).
    var tone: HudTone = .none
}

/// How a match went, for the banner at the end of it: the headline numbers, and a table by weapon.
struct MatchStats {
    var tiles: [(label: String, value: String)]
    var columns: [String]
    var rows: [[String]]
}

/// Deathmatch: one of the leaders, for the corner of the screen.
struct HudScoreRow: Equatable {
    var place: Int
    var name: String
    var score: Int
    var me: Bool
}

// MARK: What the view reads

/// A line in the list of who got whom, as it is drawn.
struct HudFeedLine {
    var id = 0
    /// When it was added, by the HUD's clock.
    var born = 0.0
    var tone = HudTone.none
    var eliminated = false
    /// News that is not a kill: just the words.
    var isText = false
    var words = ""
    var killer: String?
    var victim = ""
    /// 0xRRGGBB, already lifted towards white.
    var killerColor: UInt32 = 0xffffff
    var victimColor: UInt32 = 0xffffff
    var killerShape = -1
    var victimShape = -1
    /// W_BLAST, W_PULSE, or -1.
    var weapon = -1
    /// A ledge beside the weapon (or instead of one): they went over the edge.
    var edge = false
    var isSelf = false
}

/// A number floating up from somebody you hit.
struct HudDamageNumber {
    var key = 0
    var total = 0
    var life = 0.0
    /// How far it has floated up, in HUD pixels (before the view's scale).
    var rise = 0.0
    /// Extra size right after a hit, shrinking back to nothing over POP_TIME.
    var pop = 0.0
    var popAge = 0.0
    var world = Vec3()
    var text = ""
    var killed = false
    /// 0xRRGGBB.
    var color: UInt32 = 0xffffff
    // As of the last update: whether it is on screen, where (the point it rises from), and how.
    var shown = false
    var at = CGPoint.zero
    var scale = 1.0
    var opacity = 0.0
}

/// What a pickup is, written over it.
struct HudTag {
    var at = CGPoint.zero
    var gold = false
}

struct HudScoreCell {
    var place = ""
    var name = ""
    var score = ""
    var me = false
}

private let DAMAGE_LIFE = 0.9
private let POP_TIME = 0.16
/// How long a line stays in the list of who got whom.
private let FEED_LIFE = 7.0
private let FEED_MAX = 5
private let DAMAGE_MAX = 24
/// How far off someone's name can be read, metres; and how near the middle of the screen they must
/// be (as a slope, with a few metres' grace up close).
private let NAME_RANGE = 220.0
private let NAME_CONE = 0.09
private let NAME_NEAR = 3.0
/// How long the health bar takes to catch up with your health, and the toast to come and go.
let HUD_HEALTH_SLIDE = 0.12
let HUD_TILE_FADE = 0.15
private let TOAST_FADE = 0.25

/// What each weapon's numbers are written in.
private let WEAPON_HEX: [UInt32] = [0xff7a2a, 0x3fe8ff]

/// Text as a browser lays it out in one line: runs of spaces are a single space.
func hudCollapse(_ s: String) -> String {
    if !s.contains("  ") && !s.hasPrefix(" ") && !s.hasSuffix(" ") && !s.contains("\n") { return s }
    return s.split(whereSeparator: { $0 == " " || $0 == "\n" || $0 == "\t" }).joined(separator: " ")
}

/// A colour that glows as a name over the dark plate: their own, lifted towards white.
private func nameHex(_ c: (r: Double, g: Double, b: Double)) -> UInt32 {
    func lift(_ v: Double) -> UInt32 { UInt32(max(0, min(255, roundHalfUp((0.3 + 0.7 * max(0, min(1, v))) * 255)))) }
    return lift(c.r) << 16 | lift(c.g) << 8 | lift(c.b)
}

final class HudModel {
    // MARK: Set by the game

    /// What someone is called (a bot's id).
    var nameOf: (Int) -> String = { _ in "" }
    /// What is written under the two tiles: whatever fires the burst and the repeater on the device in hand.
    var burstLabel = "SHIFT"
    var pulseLabel = "RMB"
    /// The last line of the banner at the end of a match: how to get out of it.
    var bannerHint = "Enter — new match · Esc — menu"
    /// Time the game itself spends on a frame, milliseconds (smoothed), and the fraction of full
    /// resolution in use: for the FPS readout.
    var frameMs = 0.0
    var renderScale = 1.0
    /// The menu is up over the game: the end-of-match banner is in the menu while it is, not here.
    var menuUp = false
    /// Where the view is from and which way it looks, for telling who is under the crosshair. Left
    /// nil, it is the player's own eye and view angles as the simulation has them.
    var camera: (eye: Vec3, forward: Vec3)?

    // MARK: Read by the view

    private(set) var settings = HudSettings()
    private(set) var visible = true
    /// Out of the match (or down) and watching: no crosshair, no hit marker.
    private(set) var spectating = false
    /// The HUD's own clock: seconds of `update`.
    private(set) var now = 0.0
    private(set) var viewSize = CGSize.zero
    private(set) var royale = false

    // Health.
    private(set) var healthText = ""
    private(set) var healthRaised = false
    private(set) var healthLow = false
    private var healthFrac = 1.0
    private var healthFrom = 1.0
    private var healthSlideAt = -100.0

    // The burst and the repeater: how much of each tile is uncovered (0...1), and what is written on it.
    private(set) var burstDone = 1.0
    private(set) var burstReady = true
    private(set) var burstText = ""
    private(set) var heatDone = 1.0
    private(set) var heatOver = false
    private(set) var heatText = ""
    /// When each tile last lit up or went dark: its rim and its glow take a moment (HUD_TILE_FADE) to follow.
    private(set) var burstFlipAt = -100.0
    private(set) var heatFlipAt = -100.0
    private(set) var energyFrac = 1.0

    // Double damage, while it lasts.
    private(set) var buffShown = false
    private(set) var buffText = ""

    // Shot down.
    private(set) var deathShown = false
    private(set) var deathTitle = ""
    private(set) var deathSub = ""
    private(set) var deathCount = ""

    // Battle royale: who is left, and lives in hand.
    private(set) var aliveText = "0"
    private(set) var lives = 0
    private(set) var lifeCap = ROYALE_MAX_LIVES

    // Deathmatch: the leaders.
    private(set) var scoreLabel = ""
    private(set) var scoreCells: [HudScoreCell] = []
    private var scoreLimit = -1
    private var scoreRows: [HudScoreRow] = []

    private(set) var fpsText = ""

    // The red flash on being hurt, and the hit marker: when each last went off.
    private(set) var hurtAt = -100.0
    private(set) var hurtStrength = 0.0
    private(set) var hitAt = -100.0
    private(set) var hitKilled = false

    private(set) var toastText = ""
    /// 0 (gone) to 1 (there), moving at a steady rate; the view eases it.
    private(set) var toastFade = 0.0
    private var toastShow = false
    private var toastTimer = 0.0

    private(set) var announceTitle = ""
    private(set) var announceSub = ""
    private(set) var announceAt = -100.0

    private(set) var numbers: [HudDamageNumber] = []
    private(set) var tags: [HudTag] = []
    private(set) var tagCount = 0
    private(set) var nameTagShown = false
    private(set) var nameTagText = ""
    private(set) var nameTagAt = CGPoint.zero
    private var named = NOBODY

    private(set) var feed: [HudFeedLine] = []
    private var nextFeedId = 1

    private(set) var bannerShown = false
    private(set) var bannerTitle = ""
    private(set) var bannerSub = ""
    private(set) var bannerWon = false
    private(set) var bannerStats: MatchStats?

    // What was last shown, to tell when something has changed.
    private var lastHealth = -1
    private var lastMax = -1
    private var lastBurst = -1
    private var lastHeat = -1
    private var lastEnergy = -1
    private var lastBuff = -1
    private var lastCount = -1
    private var lastAlive = -1
    private var fpsAccum = 0.0
    private var fpsFrames = 0
    /// The longest gap between two frames since the readout last changed: a hitch shows here and nowhere else.
    private var fpsWorst = 0.0

    init() {
        numbers.reserveCapacity(DAMAGE_MAX)
        feed.reserveCapacity(FEED_MAX + 1)
        tags.reserveCapacity(8)
    }

    // MARK: What the game tells it

    func setVisible(_ v: Bool) {
        visible = v
    }

    /// Take the crosshair and the rest from the settings as they now are.
    func applySettings(_ s: HudSettings) {
        settings = s
    }

    /// Flash the hit marker.
    func hit(killed: Bool) {
        hitKilled = killed
        hitAt = now
    }

    /// Floating damage number. Hits on the same target in quick succession add up into one number
    /// rather than spamming the screen.
    func damage(key: Int, at: Vec3, amount: Int, weapon: Int, killed: Bool) {
        var index = numbers.firstIndex { $0.key == key && $0.life > 0.25 }
        if index == nil {
            index = numbers.firstIndex { $0.life <= 0 }
            if index == nil {
                if numbers.count >= DAMAGE_MAX { return }
                numbers.append(HudDamageNumber())
                index = numbers.count - 1
            }
            numbers[index!].total = 0
            numbers[index!].rise = 0
            numbers[index!].key = key
            numbers[index!].shown = false
        }
        let i = index!
        numbers[i].total += amount
        numbers[i].life = DAMAGE_LIFE
        numbers[i].world = at
        numbers[i].text = String(numbers[i].total)
        numbers[i].killed = killed
        numbers[i].color = killed ? 0xffe27a : WEAPON_HEX[max(0, min(WEAPON_HEX.count - 1, weapon))]
        // The pop is part of the number's own size (see update), so it swells about its centre.
        numbers[i].pop = killed ? 0.7 : 0.35
        numbers[i].popAge = 0
    }

    /// Red flash when you are hurt.
    func hurt(amount: Double) {
        hurtStrength = min(0.75, 0.2 + amount / 60)
        hurtAt = now
    }

    func hurt(amount: Int) {
        hurt(amount: Double(amount))
    }

    /// A new match has begun: show what its mode calls for, and forget the last one.
    func newMatch(world: World) {
        royale = world.royale
        scoreLimit = -1
        scoreRows.removeAll(keepingCapacity: true)
        scoreCells.removeAll(keepingCapacity: true)
        scoreLabel = ""
        feed.removeAll(keepingCapacity: true)
        bannerShown = false
        spectating = false
        for i in numbers.indices {
            numbers[i].life = 0
            numbers[i].shown = false
        }
        tagCount = 0
        nameTagShown = false
        named = NOBODY
        lastAlive = -1
        lastCount = -2
        lastBuff = -1
    }

    /// Add a line to the list of who got whom. `tone` picks it out: `.you` did it, or it was done to `.me`.
    func feedLine(_ text: String, tone: HudTone = .none) {
        var line = HudFeedLine()
        line.isText = true
        line.words = hudCollapse(text)
        line.tone = tone
        line.eliminated = tone == .out
        pushFeed(line)
    }

    /// Add a kill to the feed: killer, what did it, victim, and whether that put them out.
    func feedKill(_ k: FeedKill) {
        var line = HudFeedLine()
        line.tone = k.tone
        line.eliminated = k.eliminated
        // (The plates are in capitals.)
        line.killer = k.killer.map { hudCollapse($0).uppercased() }
        line.victim = hudCollapse(k.victim).uppercased()
        line.killerColor = nameHex(k.killerColor)
        line.victimColor = nameHex(k.victimColor)
        line.killerShape = k.killerShape
        line.victimShape = k.victimShape
        // How: the weapon, and a ledge if they went over the edge (pushed, or with nobody near).
        line.weapon = k.weapon == W_BLAST || k.weapon == W_PULSE ? k.weapon : -1
        line.edge = k.fell || line.weapon < 0
        line.isSelf = k.isSelf
        pushFeed(line)
    }

    private func pushFeed(_ l: HudFeedLine) {
        var line = l
        line.id = nextFeedId
        nextFeedId += 1
        line.born = now
        feed.append(line)
        while feed.count > FEED_MAX { feed.removeFirst() }
    }

    /// How the match ended for the player, across the middle of the screen until the next one.
    func showBanner(title: String, sub: String, won: Bool, stats: MatchStats? = nil) {
        bannerStats = stats
        // (The labels of the headline numbers, and the heads of the table, are in capitals.)
        if var st = stats {
            for i in st.tiles.indices { st.tiles[i].label = st.tiles[i].label.uppercased() }
            for i in st.columns.indices { st.columns[i] = st.columns[i].uppercased() }
            bannerStats = st
        }
        // (Whatever was being said a moment ago, this is the last word.)
        toastTimer = 0
        toastShow = false
        bannerTitle = hudCollapse(title)
        bannerSub = hudCollapse(sub)
        bannerWon = won
        bannerShown = true
    }

    func hideBanner() {
        bannerShown = false
    }

    /// Deathmatch: the leaders, best first (and you, if you are not among them), under how many
    /// kills win it. Cheap to call every frame: nothing happens unless something has changed.
    func setScores(limit: Int, rows: [HudScoreRow]) {
        if limit == scoreLimit && rows == scoreRows { return }
        scoreLimit = limit
        scoreRows = rows
        scoreLabel = "FIRST TO \(limit)"
        scoreCells.removeAll(keepingCapacity: true)
        for r in rows {
            scoreCells.append(HudScoreCell(place: String(r.place), name: r.name, score: String(r.score), me: r.me))
        }
    }

    /// Say what brought the player down. The screen itself shows for as long as they are down.
    func setDeath(title: String, sub: String) {
        deathTitle = hudCollapse(title)
        deathSub = hudCollapse(sub)
    }

    func clearDeath() {
        deathTitle = ""
        deathSub = ""
    }

    /// Out of the match and watching: no crosshair, no hit marker.
    func setSpectating(_ v: Bool) {
        spectating = v
    }

    /// Something worth stopping for: big letters across the middle of the upper screen, and a line under them.
    func announce(title: String, sub: String) {
        announceTitle = hudCollapse(title)
        announceSub = hudCollapse(sub)
        announceAt = now
    }

    func toast(_ text: String, seconds: Double = 1.2) {
        toastText = hudCollapse(text)
        toastShow = true
        toastTimer = seconds
    }

    // MARK: Every frame

    /// How full the health bar is drawn just now: it slides to where it should be rather than jumping.
    var healthShown: Double {
        let t = (now - healthSlideAt) / HUD_HEALTH_SLIDE
        if t >= 1 { return healthFrac }
        return healthFrom + (healthFrac - healthFrom) * hudEaseOut(max(0, t))
    }

    /// `project` says where a point in the world is on the HUD (in points, from the top left), or
    /// nil when it is behind the eye or out of sight; `size` is the HUD's own size in points.
    func update(dt: Double, world: World, project: (Vec3) -> CGPoint?, size: CGSize) {
        now += dt
        viewSize = size
        let p = world.player

        // --- vitals ---
        // Health is shown against the most it can be just now, which hurting other players raises a little.
        let hp = max(0, Int(p.health.rounded(.up)))
        let most = Int(p.maxHealth.rounded(.down))
        if hp != lastHealth || most != lastMax {
            let first = lastHealth < 0
            lastHealth = hp
            lastMax = most
            let base = PLAYER_MAX_HEALTH
            healthText = String(hp)
            healthRaised = Double(most) > base
            healthLow = Double(hp) <= base * 0.3
            let frac = min(1, Double(hp) / Double(max(1, most)))
            healthFrom = first ? frac : healthShown
            healthFrac = frac
            healthSlideAt = now
        }
        // The burst: seconds until it is back, then ready, lit up.
        let wait = max(0, p.burstAt - world.time)
        let ready = Int(roundHalfUp((1 - wait / BURST_COOLDOWN) * 200))
        // (Whether it is back is part of what is shown: the last sliver of the wait rounds to the same fraction as none.)
        let burstKey = ready + (wait <= 0 ? 1000 : 0)
        if burstKey != lastBurst {
            if lastBurst >= 0 && burstReady != (wait <= 0) { burstFlipAt = now }
            lastBurst = burstKey
            burstDone = Double(ready) / 200
            burstReady = wait <= 0
            burstText = wait <= 0 ? "" : String(Int(wait.rounded(.up)))
        }
        // The repeater: how much firing it has left; when it has overheated, the seconds until it is back.
        let heatKey = Int(roundHalfUp((1 - p.heat) * 200)) + (p.overheated ? 1000 : 0)
        if heatKey != lastHeat {
            if lastHeat >= 0 && heatOver != p.overheated { heatFlipAt = now }
            lastHeat = heatKey
            heatDone = 1 - p.heat
            heatOver = p.overheated
            heatText = p.overheated ? String(format: "%.1f", p.heat * world.pulseCoolTime) : ""
        }
        let energy = Int(roundHalfUp(p.energy))
        if energy != lastEnergy {
            lastEnergy = energy
            energyFrac = max(0, min(1, p.energy / ENERGY_MAX))
        }
        // --- double damage, while it lasts ---
        let boost = Int(max(0, p.damageUntil - world.time).rounded(.up))
        if boost != lastBuff {
            lastBuff = boost
            buffShown = boost > 0
            buffText = "DOUBLE DAMAGE \(boost)"
        }

        // --- shot down: count the seconds until you are back ---
        let waiting = p.down && p.alive
        let count = waiting ? Int(max(0, p.respawnAt - world.time).rounded(.up)) : -1
        if count != lastCount {
            lastCount = count
            deathShown = waiting
            spectating = waiting || !p.alive
            if waiting { deathCount = "Back in \(count)" }
        }

        if world.royale {
            let alive = world.standing
            if alive != lastAlive {
                lastAlive = alive
                aliveText = String(alive)
            }
            lives = p.lives
            // Fewer can be held as the match goes on: the places that are gone, go.
            lifeCap = world.lifeCap
        }

        // --- fps ---
        // Frames per second as displayed, the time the game itself spends on a frame (so there is
        // something to read when the display is the limit), and the resolution when it has been
        // lowered to keep up.
        if settings.showFps {
            fpsAccum += dt
            fpsFrames += 1
            fpsWorst = max(fpsWorst, dt)
            if fpsAccum >= 0.5 {
                let scale = renderScale < 0.995 ? " · \(Int(roundHalfUp(renderScale * 100)))% res" : ""
                fpsText =
                    "\(Int(roundHalfUp(Double(fpsFrames) / fpsAccum))) fps · \(String(format: "%.1f", frameMs)) ms · worst \(Int(roundHalfUp(fpsWorst * 1000))) ms\(scale)"
                fpsWorst = 0
                fpsAccum = 0
                fpsFrames = 0
            }
        }

        // --- toast ---
        if toastTimer > 0 {
            toastTimer -= dt
            if toastTimer <= 0 { toastShow = false }
        }
        if toastShow {
            toastFade = min(1, toastFade + dt / TOAST_FADE)
        } else if toastFade > 0 {
            toastFade = max(0, toastFade - dt / TOAST_FADE)
        }

        // --- the kill feed: lines go when their time is up ---
        while let first = feed.first, now - first.born >= FEED_LIFE { feed.removeFirst() }

        // --- what each pickup is: "2x" over double damage, "+100" over health ---
        tagCount = 0
        for pk in world.pickups where pk.active {
            guard let at = project(Vec3(pk.pos.x, pk.pos.y + 3.2, pk.pos.z)) else { continue }
            if tagCount == tags.count { tags.append(HudTag()) }
            tags[tagCount].at = at
            tags[tagCount].gold = pk.kind == .damage
            tagCount += 1
        }

        lookAt(world, project)

        // --- damage numbers ---
        for i in numbers.indices {
            if numbers[i].life <= 0 { continue }
            numbers[i].life -= dt
            if numbers[i].life <= 0 {
                numbers[i].shown = false
                continue
            }
            numbers[i].rise += dt * 42
            guard let at = project(numbers[i].world) else {
                numbers[i].shown = false
                continue
            }
            numbers[i].popAge += dt
            let k = max(0, 1 - numbers[i].popAge / POP_TIME)
            numbers[i].at = at
            numbers[i].scale = 1 + numbers[i].pop * k * k
            numbers[i].opacity = min(1, numbers[i].life / 0.3)
            numbers[i].shown = true
        }
    }

    /// Whoever you are looking at, near enough to make out: their name over their head. Only one
    /// at a time: the one nearest the middle of the screen.
    private func lookAt(_ world: World, _ project: (Vec3) -> CGPoint?) {
        let p = world.player
        var best = NOBODY
        if p.alive && !p.down {
            let eye = camera?.eye ?? Vec3(p.origin.x, p.origin.y + world.eyeHeight, p.origin.z)
            let look = camera?.forward ?? viewForward(yaw: p.yaw, pitch: p.pitch)
            var bestOff = Double.infinity
            for t in world.bots {
                if !t.alive || t.out { continue }
                let dx = t.pos.x - eye.x
                let dy = t.pos.y - eye.y
                let dz = t.pos.z - eye.z
                let along = dx * look.x + dy * look.y + dz * look.z
                if along < 1 || along > NAME_RANGE { continue }
                // How far off the line you are looking along they are: a few metres up close, a few degrees further off.
                let off = max(0, dx * dx + dy * dy + dz * dz - along * along).squareRoot()
                if off > max(NAME_NEAR, along * NAME_CONE) || off / along >= bestOff { continue }
                if world.terrain.rayBlocked(eye.x, eye.y, eye.z, t.pos.x, t.pos.y + 1, t.pos.z) { continue }
                best = t.id
                bestOff = off / along
            }
        }
        if best == NOBODY {
            nameTagShown = false
            named = NOBODY
            return
        }
        let t = world.bots[best]
        if best != named {
            named = best
            nameTagText = nameOf(best)
        }
        if let at = project(Vec3(t.pos.x, t.pos.y + 2.2, t.pos.z)) {
            nameTagAt = at
            nameTagShown = true
        } else {
            nameTagShown = false
        }
    }
}

// MARK: Easing

/// A CSS cubic-bezier timing function: how far along something is, `t` (0...1) of the way through its time.
func hudBezier(_ x1: Double, _ y1: Double, _ x2: Double, _ y2: Double, _ t: Double) -> Double {
    if t <= 0 { return 0 }
    if t >= 1 { return 1 }
    let cx = 3 * x1
    let bx = 3 * (x2 - x1) - cx
    let ax = 1 - cx - bx
    // Find the curve parameter at which x is t (Newton, which settles in a few steps on these curves)...
    var u = t
    for _ in 0..<8 {
        let x = ((ax * u + bx) * u + cx) * u - t
        if abs(x) < 1e-5 { break }
        let d = (3 * ax * u + 2 * bx) * u + cx
        if abs(d) < 1e-6 { break }
        u = max(0, min(1, u - x / d))
    }
    // ...and read y off there.
    let cy = 3 * y1
    let by = 3 * (y2 - y1) - cy
    let ay = 1 - cy - by
    return ((ay * u + by) * u + cy) * u
}

func hudEase(_ t: Double) -> Double { hudBezier(0.25, 0.1, 0.25, 1, t) }
func hudEaseIn(_ t: Double) -> Double { hudBezier(0.42, 0, 1, 1, t) }
func hudEaseOut(_ t: Double) -> Double { hudBezier(0, 0, 0.58, 1, t) }
func hudEaseInOut(_ t: Double) -> Double { hudBezier(0.42, 0, 0.58, 1, t) }
