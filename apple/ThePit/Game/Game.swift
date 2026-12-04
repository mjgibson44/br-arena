// Ties everything together: runs the simulation at a fixed tick rate, turns its events into sights
// and sounds, and draws an interpolated view of it every display frame.

import CoreGraphics
import Foundation
import MetalKit
import QuartzCore

private let MAX_TICKS_PER_FRAME = 16

/// Sand kicked up by skiing glows this colour; boosters burn this one.
private let SPRAY = (1.0, 0.8, 0.55)
private let EXHAUST = (0.55, 0.88, 1.0)
private let WHITE = (1.0, 1.0, 1.0)

/// 1st, 2nd, 3rd, 4th...
func ordinal(_ n: Int) -> String {
    let tens = n % 100
    let suffix: String
    if tens >= 11 && tens <= 13 {
        suffix = "th"
    } else {
        switch n % 10 {
        case 1: suffix = "st"
        case 2: suffix = "nd"
        case 3: suffix = "rd"
        default: suffix = "th"
        }
    }
    return "\(n)\(suffix)"
}

final class Game {
    enum State {
        case loading
        case menu
        case playing
    }

    let settings = GameSettings()
    let renderer: Renderer
    let input: Input
    let gamepad = Gamepad()
    let sfx = Sfx()
    let hud = HudModel()
    let menu = MenuModel()
    /// The match in progress. A new one replaces it.
    private(set) var world: World!

    private let effects = Effects()
    private let projectiles = ProjectileViews()
    private var bots: BotViews!
    private let dust = Dust()
    /// The deathmatch map. Its ground is the ground of every match, whatever the mode.
    private var baseMap: MapData!
    /// Everyone's own colour, by who they are (PLAYER or a bot's id): what their shots are drawn in.
    private var colors: [Int: (Double, Double, Double)] = [:]
    /// And their shape (an index into SHAPE_NAMES). You have none: you are round.
    private var shapes: [Int: Int] = [:]
    /// Play was asked for by way of "New match": start over rather than carry on.
    private var wantNewMatch = false

    private(set) var state = State.loading
    /// Until the first Play, the arena runs in the background behind the menu.
    private var attract = true

    /// When set, every battle royale is this one, rather than a new one each time. Used by automated checks.
    var matchSeed: UInt32?
    /// When set, this decides what the player does instead of the player. Used by automated checks.
    var autopilot: ((Game, inout UserCmd) -> Void)?
    /// Told when play starts and stops, so that whatever owns the window can take the mouse and give it back.
    var onPlayingChanged: ((Bool) -> Void)?

    private var cmd = UserCmd()
    private var acc = 0.0
    private var last = 0.0
    private var nextSpawn = 1
    private var idleTime = 0.0
    private var redrawWanted = true
    /// Chooses the resolution that keeps the frame rate up, from the frame rate measured here.
    private let auto = AutoScale()
    private var rateTime = 0.0
    private var rateFrames = 0
    /// View yaw of the spawn point last used.
    private var spawnYaw = 0.0
    private var sprayDebt = 0.0
    private var warnedBounds = false
    private(set) var camera = Camera()
    /// Seconds of play, for what moves by itself on screen.
    private var playTime = 0.0
    /// The size of the view, in points.
    private(set) var viewSize = CGSize(width: 1280, height: 720)

    init(device: MTLDevice) throws {
        renderer = try Renderer(device: device)
        input = Input(settings: settings)
        hud.nameOf = botName
        hud.setVisible(false)
        menu.loading = 0
        menu.visible = true
        menu.padConnected = gamepad.connected

        settings.onChange = { [weak self] in self?.applySettings() }
        gamepad.onChange = { [weak self] connected in self?.menu.padConnected = connected }
        menu.onPlay = { [weak self] in self?.play() }
        menu.onNewMatch = { [weak self] in
            self?.wantNewMatch = true
            self?.play()
        }
        menu.onLeave = { [weak self] in
            // The match behind the menu is over with: the next Play starts a fresh one.
            self?.wantNewMatch = true
            self?.menu.show(paused: false)
            self?.redrawWanted = true
        }
        input.onAction = { [weak self] action in self?.act(action) }
    }

    /// Build the level and everything that draws it, away from the main thread; the menu shows how
    /// far along that is, and offers Play when it is done.
    func load() {
        let device = renderer.device
        let queue = renderer.queue
        let menu = self.menu
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let started = CACurrentMediaTime()
            let terrain = buildTerrain { f in DispatchQueue.main.async { if menu.loading != nil { menu.loading = f * 0.4 } } }
            let map = buildDuneSea(mode: .deathmatch, terrain: terrain)
            do {
                let assets = try GroundAssets(device: device, queue: queue, map: map) { f in
                    DispatchQueue.main.async { if menu.loading != nil { menu.loading = 0.4 + f * 0.6 } }
                }
                let ms = Int(((CACurrentMediaTime() - started) * 1000).rounded())
                DispatchQueue.main.async {
                    print("[the pit] \(map.name): ground mesh of \(assets.triangles) triangles, built in \(ms) ms")
                    self?.finishLoading(map, assets)
                }
            } catch {
                DispatchQueue.main.async { menu.note = "Could not build the arena: \(error)" }
            }
        }
    }

    private func finishLoading(_ map: MapData, _ assets: GroundAssets) {
        baseMap = map
        // Behind the start menu it is always the open arena, with nobody shooting.
        world = World(map: map)
        renderer.install(assets)
        bots = BotViews(world: world, looks: makeLooks())
        applySettings()
        drainEvents()
        input.setView(world.player.yaw, 0)
        sfx.start()
        state = .menu
        menu.loading = nil
        menu.show(paused: false)
        last = CACurrentMediaTime()
    }

    // MARK: - State changes

    private func applySettings() {
        sfx.setVolume(settings.data.volume)
        hud.applySettings(settings.hud)
        if state != .loading { applyTuning() }
        redrawWanted = true
    }

    /// Hand the current match the gameplay numbers, and say how the bots play.
    private func applyTuning() {
        world.apply(Tuning())
        // Nobody shoots at the view behind the start menu.
        world.botsShoot = !attract
        world.botHard = settings.data.hardBots
    }

    /// The fraction of full resolution to draw at right now.
    private func renderScale() -> Double {
        let s = settings.data
        let scale = s.autoScale ? s.renderScale * auto.scale : s.renderScale
        hud.renderScale = scale
        return scale
    }

    /// The menu's Play, Resume and New match all come here.
    func play() {
        if state == .loading { return }
        menu.note = ""
        enterPlaying()
    }

    private func enterPlaying() {
        if state == .loading { return }
        let mode = settings.data.mode
        let w = world!
        // Carry on with the match behind the menu, unless there is none yet, it is over, or a
        // different game (or a fresh one) has been asked for.
        if attract || wantNewMatch || mode != w.mode || w.over || (w.royale && !w.player.alive) {
            beginMatch(mode, first: attract)
        }
        state = .playing
        input.active = true
        input.releaseAll()
        menu.note = ""
        menu.hide()
        hud.menuUp = false
        hud.setVisible(true)
        sfx.resume()
        last = CACurrentMediaTime()
        onPlayingChanged?(true)
    }

    /// Throw away the match in progress and start another: a new world, and new views of
    /// everything in it. The ground itself, and what draws it, is the same for every match.
    private func beginMatch(_ mode: GameMode, first: Bool) {
        attract = false
        wantNewMatch = false
        let royale = mode != .deathmatch
        let map = royale ? buildDuneSea(mode: mode, terrain: baseMap.terrain, bots: Tuning().royaleBots) : baseMap!
        // Every battle royale is a different one; the open arena is always the same.
        if royale {
            world = World(map: map, seed: matchSeed ?? UInt32.random(in: 0..<0x7fff_ffff))
        } else {
            world = World(map: map)
        }
        menu.setResult(nil, nil)
        bots = BotViews(world: world, looks: makeLooks())
        projectiles.clear()
        applyTuning()
        hud.newMatch(world: world)
        acc = 0
        nextSpawn = 1
        warnedBounds = false
        // The world announced where the player starts: face the way that says.
        drainEvents()
        input.setView(spawnYaw, 0)
        if royale {
            hud.toast("Solo royale  ·  the ground falls away from the outside in  ·  last one standing wins", seconds: 7)
        } else if !first {
            hud.toast("Deathmatch  ·  the open arena", seconds: 3)
        } else if input.usingPad || !Platform.hasKeyboard {
            hud.toast("You ski by yourself  ·  hold L2 to boost up the next rise  ·  R2 blast, R1 pulse", seconds: 7)
        } else {
            hud.toast("You ski by yourself  ·  hold Space to boost up the next rise  ·  left click blast, right click pulse", seconds: 7)
        }
    }

    /// Put the menu up over the match.
    func pause() {
        if state != .playing { return }
        state = .menu
        input.active = false
        input.releaseAll()
        sfx.setAmbience(speed: 0, skiing: false, boosting: false)
        let w = world!
        // (Unless what was being played has just been left: then it is back to choosing.)
        if wantNewMatch {
            menu.show(paused: false)
        } else {
            menu.show(paused: true, mode: w.mode, over: w.over || (w.royale && !w.player.alive))
        }
        hud.menuUp = true
        redrawWanted = true
        onPlayingChanged?(false)
    }

    /// The window has gone to the background, or come back.
    func setForeground(_ on: Bool) {
        if on {
            if state == .playing { sfx.resume() }
            last = CACurrentMediaTime()
        } else {
            pause()
            sfx.suspend()
        }
    }

    private func act(_ action: InputAction) {
        switch action {
        case .pause:
            pause()
        case .respawn:
            if state != .playing { return }
            // Step through the spawn points in turn, so the key always takes you somewhere new.
            if world.royale {
                hud.toast("No respawning in a battle royale: lives are what bring you back", seconds: 2.5)
            } else {
                world.respawnPlayer(nextSpawn)
                nextSpawn += 1
            }
        case .restart:
            if state != .playing { return }
            // Once a match is decided for you, this starts the next.
            let w = world!
            if w.over || (w.royale && !w.player.alive) { beginMatch(w.mode, first: false) }
        }
    }

    /// The match is decided, or over for you: the main button now means "another".
    private var matchDone: Bool {
        let w = world!
        return w.over || (w.royale && !w.player.alive)
    }

    // MARK: - Looks

    /// Give everyone in the match a colour and a shape of their own: the bots, which wear theirs,
    /// and you, whose shots are yours.
    private func makeLooks() -> [Look] {
        let looks = assignLooks(botCount: world.bots.count)
        colors.removeAll()
        shapes.removeAll()
        // You are always an orange circle: nobody else is orange, and nobody else is round.
        let ours = rgb(hex: PLAYER_HEX)
        colors[PLAYER] = (ours.r, ours.g, ours.b)
        for (id, look) in looks.enumerated() {
            let c = look.color
            colors[id] = (c.r, c.g, c.b)
            shapes[id] = look.shape
        }
        return looks
    }

    /// The colour of whoever fired a shot: PLAYER, or a bot's id.
    private func colorOf(_ owner: Int) -> (Double, Double, Double) {
        colors[owner] ?? WHITE
    }

    // MARK: - Scores and results

    /// Deathmatch: the five with the most kills (and you, wherever you are), for the corner of the screen.
    private func showScores() {
        let w = world!
        var all: [(id: Int, score: Int)] = [(PLAYER, w.score(of: PLAYER))]
        for t in w.bots { all.append((t.id, w.score(of: t.id))) }
        all.sort { $0.score != $1.score ? $0.score > $1.score : $0.id < $1.id }
        var rows: [HudScoreRow] = []
        for (i, r) in all.enumerated() {
            rows.append(HudScoreRow(place: i + 1, name: r.id == PLAYER ? "You" : botName(r.id), score: r.score, me: r.id == PLAYER))
        }
        var top = Array(rows.prefix(5))
        if let mine = rows.first(where: { $0.me }), !top.contains(where: { $0.me }), top.count == 5 { top[4] = mine }
        hud.setScores(limit: w.scoreLimit, rows: top)
    }

    private func killTally() -> String {
        var kills = 0
        for st in world.stats { kills += st.kills }
        return "\(kills) \(kills == 1 ? "kill" : "kills")"
    }

    /// How the match has gone for you, for the screen at the end of it.
    private func matchStats() -> MatchStats {
        let w = world!
        func pct(_ hits: Int, _ shots: Int) -> String {
            shots > 0 ? "\(Int(roundHalfUp(Double(min(hits, shots)) / Double(shots) * 100)))%" : "–"
        }
        var shots = 0
        var hits = 0
        var damage = 0
        var kills = 0
        var rows: [[String]] = []
        for (i, st) in w.stats.enumerated() {
            shots += st.shots
            hits += st.hits
            damage += st.damage
            kills += st.kills
            rows.append([w.weapons[i].name, String(st.shots), String(st.hits), pct(st.hits, st.shots), String(st.damage), String(st.kills)])
        }
        return MatchStats(
            tiles: [
                ("Kills", String(kills)),
                ("Damage", String(damage)),
                ("Accuracy", pct(hits, shots)),
                ("Deaths", String(w.deaths)),
                ("Top speed", "\(Int(roundHalfUp(w.topSpeed * 3.6))) km/h"),
            ],
            columns: ["", "Shots", "Hits", "Accuracy", "Damage", "Kills"],
            rows: rows)
    }

    // MARK: - Simulation events -> presentation

    /// Where one of your own shots appears to come from, for an eye at `eye` with the given view:
    /// low and to one side (the blast from the left, the repeater from the right), from where it
    /// eases onto the line it is really travelling.
    private func muzzle(from eye: Vec3, yaw: Double, pitch: Double, side: Double) -> Vec3 {
        let (fwd, right, up) = viewBasis(yaw: yaw, pitch: pitch)
        let across = 0.42 * side
        let down = -0.34
        let depth = 0.8
        return Vec3(
            eye.x + right.x * across + up.x * down + fwd.x * depth,
            eye.y + right.y * across + up.y * down + fwd.y * depth,
            eye.z + right.z * across + up.z * down + fwd.z * depth)
    }

    private func drainEvents() {
        // (Handling an event never adds one: whatever is here now is all there is.)
        let events = world.events
        world.events.removeAll(keepingCapacity: true)
        for e in events { handle(e) }
    }

    private func handle(_ e: GameEvent) {
        let world = self.world!
        let playing = state == .playing
        switch e {
        case .land(let speed):
            sfx.land(speed: speed)

        case .fire(let weapon, let projId, let owner, let pos, let dir, _):
            if owner != PLAYER {
                // Someone else's shot: it starts where the simulation says, in their colour.
                let c = colorOf(owner)
                sfx.fire(weapon: weapon, at: pos)
                projectiles.spawn(world: world, projId: projId, weapon: weapon, from: nil, color: c)
                effects.addLight(pos.x, pos.y, pos.z, c.0 * 1.3, c.1 * 1.3, c.2 * 1.3, weapon == W_PULSE ? 4 : 7, 0.1)
                return
            }
            if weapon == W_BLAST { input.consumeAttack() }
            sfx.fire(weapon: weapon)
            let m = muzzle(from: Vec3.ma(pos, dir, -MUZZLE_FORWARD), yaw: cmd.yaw, pitch: cmd.pitch, side: weapon == W_BLAST ? -1 : 1)
            let c = colorOf(PLAYER)
            projectiles.spawn(world: world, projId: projId, weapon: weapon, from: m, color: c)
            effects.addLight(m.x, m.y, m.z, c.0 * 0.8, c.1 * 0.8, c.2 * 0.8, weapon == W_PULSE ? 3 : 4.5, weapon == W_PULSE ? 0.06 : 0.1)

        case .impact(let weapon, let projId, let owner, let pos, let normal, let direct):
            projectiles.end(projId)
            let def = world.weapons[weapon]
            let whose = colorOf(owner)
            if weapon == W_BLAST {
                effects.blast(pos, normal, onSurface: !direct, splashRadius: def.splashRadius, color: whose)
            } else {
                effects.pulseImpact(pos, normal, onSurface: !direct, splashRadius: def.splashRadius, color: whose)
            }
            sfx.impact(weapon: weapon, at: pos)

        case .projectileExpired(let projId):
            projectiles.end(projId)

        case .hit(let weapon, let botId, let attacker, let damage, _, let killed, _):
            guard botId >= 0 && botId < world.bots.count else { return }
            let t = world.bots[botId]
            bots.onHit(botId)
            // Marks, numbers and the sound of a hit are for your own shots; bots fighting each other get none.
            if attacker == PLAYER {
                hud.hit(killed: killed)
                hud.damage(key: botId, at: t.pos, amount: damage, weapon: weapon, killed: killed)
                sfx.hit(damage: Double(damage))
                if killed { sfx.kill() }
            }
            if killed {
                sfx.targetPop(at: t.pos)
                // A player goes out like a star.
                effects.starBurst(t.pos, hex: bots.hex(of: botId), radius: t.radius)
            }

        case .botSpawn(let botId):
            guard botId >= 0 && botId < world.bots.count else { return }
            let t = world.bots[botId]
            effects.botSpawn(t.pos, hex: bots.hex(of: botId), radius: t.radius)

        case .playerDamage(let damage, _, _, _):
            hud.hurt(amount: damage)
            sfx.pain()

        case .playerDeath(let attacker, let fell, let eliminated):
            if playing { sfx.down() }
            // (Out of it altogether: the banner says so.)
            if eliminated { return }
            let how = fell ? "OVER THE EDGE" : attacker == PLAYER ? "YOUR OWN BLAST" : "SHOT DOWN"
            var sub = fell || attacker < 0 ? "" : "by \(world.royale ? botName(attacker) : "a bot")"
            if world.royale {
                let left = world.player.lives
                sub += "\(sub.isEmpty ? "" : "  ·  ")\(left == 0 ? "no spare lives left" : left == 1 ? "1 spare life left" : "\(left) spare lives left")"
            }
            hud.setDeath(title: how, sub: sub)

        case .respawn(let yaw):
            input.setView(yaw, 0)
            spawnYaw = yaw
            if playing { sfx.respawn() }

        case .burst:
            if playing { sfx.rush() }

        case .kill(let killer, let victim, let fell, let weapon, let eliminated):
            let victimName = victim == PLAYER ? "You" : botName(victim)
            let own = killer == victim
            let nobody = killer == NOBODY
            let kc = colorOf(killer)
            let vc = colorOf(victim)
            hud.feedKill(
                FeedKill(
                    killer: own || nobody ? nil : killer == PLAYER ? "You" : botName(killer), victim: victimName, killerColor: (kc.0, kc.1, kc.2),
                    victimColor: (vc.0, vc.1, vc.2), killerShape: shapes[killer] ?? -1, victimShape: shapes[victim] ?? -1, weapon: weapon, fell: fell, isSelf: own,
                    eliminated: eliminated, tone: victim == PLAYER ? .me : killer == PLAYER ? .you : .none))
            if killer == PLAYER && victim != PLAYER && playing {
                sfx.life()
                let lives = world.player.lives
                hud.toast(
                    world.royale
                        ? "\(eliminated ? "Knocked out" : "Shot down") \(victimName)  ·  \(lives) spare \(lives == 1 ? "life" : "lives") banked" : "Shot down \(victimName)",
                    seconds: 3)
            }

        case .drop(let health, let damage):
            if !playing { return }
            var parts: [String] = []
            if health > 0 { parts.append(health == 1 ? "1 health" : "\(health) health") }
            if damage > 0 { parts.append(damage == 1 ? "1 double damage" : "\(damage) double damage") }
            hud.toast("Incoming from the sky  ·  \(parts.joined(separator: ", "))  ·  look for the lights", seconds: 6)
            sfx.life()

        case .pickup(let kind, let who, let pos):
            let gold = kind == .damage
            effects.addLight(pos.x, pos.y, pos.z, gold ? 1.6 : 0.5, gold ? 1.2 : 1.6, gold ? 0.3 : 0.6, 16, 0.4)
            if who == PLAYER {
                if playing { sfx.life() }
                hud.toast(gold ? "Double damage for 15 seconds" : "+100 health, and room for it", seconds: 3.5)
            } else if world.royale {
                hud.feedLine("\(botName(who)) took \(gold ? "double damage" : "health")")
            }

        case .zone:
            if !playing { return }
            sfx.collapse()
            if world.player.alive { hud.toast("The ground is falling away  ·  it will not stop", seconds: 4) }

        case .lifeCap(let cap):
            if playing && world.player.alive {
                hud.toast(cap == 1 ? "From here on, nobody holds more than 1 spare life" : "From here on, nobody holds more than \(cap) spare lives", seconds: 4)
            }

        case .matchOver(let won, let place, let of):
            let stats = matchStats()
            let tally = killTally()
            if !world.royale {
                // A deathmatch: somebody has got to the score.
                let sub = won ? "First to \(world.scoreLimit)" : "\(ordinal(place)) of \(of)  ·  \(world.score(of: PLAYER)) of \(world.scoreLimit)"
                menu.setResult((won ? "Victory" : "Match over", sub), stats)
                hud.showBanner(title: won ? "VICTORY" : "MATCH OVER", sub: sub, won: won, stats: stats)
                if won && playing { sfx.victory() }
            } else if won {
                let sub = "Last one standing of \(of)  ·  \(tally)"
                menu.setResult(("Victory", sub), stats)
                hud.showBanner(title: "VICTORY", sub: sub, won: true, stats: stats)
                if playing { sfx.victory() }
            } else {
                let sub = "\(ordinal(place)) of \(of)  ·  \(tally)"
                menu.setResult(("Knocked out", sub), stats)
                hud.showBanner(title: "KNOCKED OUT", sub: sub, won: false, stats: stats)
                hud.setSpectating(true)
            }
        }
    }

    // MARK: - Frame loop

    /// Called once for every frame the display shows. `scale` is how many pixels the screen has to
    /// the point.
    func frame(in view: MTKView, scale: CGFloat) {
        let now = CACurrentMediaTime()
        var dt = now - last
        last = now
        if !(dt > 0) { dt = 0 }
        /// The true time since the last frame: what the frame rate is measured from.
        let elapsed = dt
        if dt > 0.1 { dt = 0.1 }  // the window was in the background, or a long hitch

        viewSize = view.bounds.size
        let size = Renderer.drawableSize(points: viewSize, scale: scale, renderScale: renderScale())
        if view.drawableSize != size {
            view.drawableSize = size
            redrawWanted = true
        }
        if viewSize.height > 0 { camera.aspect = Double(viewSize.width / viewSize.height) }

        if state == .loading {
            renderer.draw(in: view, camera: camera, time: 0, collapseRadius: NO_COLLAPSE, dust: dust.state, effects: effects, pools: [])
            return
        }

        readGamepad(dt)

        if state == .menu && !attract {
            // Paused: nothing is moving, so redraw only a few times a second (enough to follow
            // setting changes and resizes) and spare the GPU.
            idleTime += dt
            rateTime = 0
            rateFrames = 0
            if idleTime < 0.12 && !redrawWanted { return }
            idleTime = 0
            redrawWanted = false
            step(dt, view)
            return
        }
        redrawWanted = false
        let before = CACurrentMediaTime()
        step(dt, view)
        // What a frame costs here, smoothed, for the FPS readout.
        hud.frameMs += ((CACurrentMediaTime() - before) * 1000 - hud.frameMs) * 0.05
        measureRate(elapsed)
    }

    /// The controller: its sticks and triggers go to the game while it is being played, and its
    /// buttons work whatever is on screen.
    private func readGamepad(_ dt: Double) {
        let (pad, presses) = gamepad.poll()
        if state == .playing {
            input.setPad(pad, dt: dt)
            if presses.menu {
                pause()
            } else if presses.respawn {
                act(.respawn)
            } else if presses.confirm && matchDone {
                act(.restart)
            }
        } else if menu.visible && !Platform.menuTakesController {
            // (Where the system does not drive the menu from the controller itself.)
            if presses.confirm {
                menu.primary()
            } else if presses.menu || presses.back {
                menu.back()
            }
        }
        // What the prompts on screen call the buttons.
        let padInHand = input.usingPad || !Platform.hasKeyboard
        hud.burstLabel = padInHand ? "L1" : "SHIFT"
        hud.pulseLabel = padInHand ? "R1" : "RMB"
        hud.bannerHint = padInHand ? "A — new match · Menu — menu" : "Enter — new match · Esc — menu"
    }

    /// Keep count of the frame rate actually achieved, half a second at a time, and let the
    /// resolution follow it if that is switched on.
    private func measureRate(_ dt: Double) {
        if dt > 0.5 || dt <= 0 {
            // The window was away, or something stalled: not a measurement of anything.
            rateTime = 0
            rateFrames = 0
            return
        }
        rateTime += dt
        rateFrames += 1
        if rateTime < 0.5 { return }
        let fps = Double(rateFrames) / rateTime
        rateTime = 0
        rateFrames = 0
        if settings.data.autoScale { _ = auto.update(fps) }
    }

    /// Advance by `dt` seconds of real time and draw.
    private func step(_ dt: Double, _ view: MTKView) {
        let world = self.world!
        let running = state == .playing || (state == .menu && attract)

        if running {
            acc += dt
            var ticks = 0
            while acc >= TICK_DT && ticks < MAX_TICKS_PER_FRAME {
                if state == .playing {
                    input.buildCmd(&cmd, TICK_DT)
                    autopilot?(self, &cmd)
                } else {
                    // Behind the start menu: stand still and look slowly around.
                    input.yaw += TICK_DT * 0.045
                    cmd.forward = 0
                    cmd.right = 0
                    cmd.ski = false
                    cmd.boost = false
                    cmd.attack = false
                    cmd.pulse = false
                    cmd.burst = false
                    cmd.yaw = input.yaw
                    cmd.pitch = input.pitch
                }
                // (A new match can start in the middle of this: carry on with whichever world is current.)
                self.world.step(cmd)
                drainEvents()
                acc -= TICK_DT
                ticks += 1
            }
            if ticks == MAX_TICKS_PER_FRAME { acc = 0 }  // can't keep up: drop the backlog
        }
        if self.world !== world {
            // The match was replaced while stepping: draw the new one from the next frame.
            redrawWanted = true
        }
        let w = self.world!

        let fxDt = running ? dt : 0
        let alpha = min(1, acc / TICK_DT)
        updateView(fxDt, alpha)
        presentGlide(fxDt, running)

        let eye = camera.eye
        bots.update(world: w, alpha: alpha, dt: fxDt, eye: eye, effects: effects)
        drawPickups(world: w, alpha: alpha, eye: eye, effects: effects)
        projectiles.update(alpha: alpha, dt: fxDt, eye: eye, effects: effects)
        effects.update(fxDt, cameraPos: eye)
        if state == .playing {
            let cam = camera
            let width = Double(viewSize.width)
            let height = Double(viewSize.height)
            hud.camera = (cam.eye, cam.basis.forward)
            hud.update(dt: dt, world: w, project: { cam.project($0, width: width, height: height) }, size: viewSize)
            if !w.royale { showScores() }
        }

        sfx.setListener(pos: eye, fwd: camera.basis.forward)
        renderer.draw(
            in: view, camera: camera, time: playTime, collapseRadius: w.royale ? w.zone.radius : NO_COLLAPSE, dust: dust.state, effects: effects, pools: bots.pools)
    }

    /// Sights and sounds of skiing and boosting: spray, exhaust, light pools, wind.
    private func presentGlide(_ dt: Double, _ running: Bool) {
        let world = self.world!
        let p = world.player
        let terrain = world.terrain
        let eye = camera.eye
        let playing = state == .playing
        let speed = hyp(p.velocity.x, p.velocity.y, p.velocity.z)

        // You are an orb of light too: it pools on the sand under you and fades as you climb.
        let ground = terrain.height(eye.x, eye.z)
        let altitude = max(0, eye.y - GLIDE_HOVER - ground)
        let pool = max(0, 1 - altitude / 16)
        if pool > 0 {
            effects.frameLight(eye.x, ground + GLIDE_HOVER * 0.9, eye.z, 0.22 * pool, 0.2 * pool, 0.16 * pool, 8.5 + altitude * 0.6)
        }

        if running && dt > 0 {
            // Spray thrown up by skis, in proportion to distance covered.
            if p.skiing && speed > 6 {
                sprayDebt += speed * dt * 0.55
                while sprayDebt >= 1 {
                    sprayDebt -= 1
                    effects.skiSpray(eye.x, ground, eye.z, p.velocity.x, p.velocity.y, p.velocity.z, SPRAY.0, SPRAY.1, SPRAY.2)
                }
            }
            if p.boosting {
                effects.boostExhaust(eye.x, eye.y - GLIDE_RADIUS, eye.z, p.velocity.x, p.velocity.y, p.velocity.z, EXHAUST.0, EXHAUST.1, EXHAUST.2)
            }
            // The bots leave the same traces, which is how you read what they are doing from afar.
            for t in world.bots where t.alive {
                let d = hyp(t.pos.x - eye.x, t.pos.z - eye.z)
                if d > 450 { continue }
                let c = bots.light(of: t.id)
                let b = t.body
                let v = b.velocity
                if b.skiing && Double.random(in: 0..<1) < dt * 40 { effects.skiSpray(b.origin.x, b.origin.y, b.origin.z, v.x, v.y, v.z, c.0, c.1, c.2) }
                if b.boosting && Double.random(in: 0..<1) < dt * 50 {
                    effects.boostExhaust(t.pos.x, t.pos.y - t.radius * 0.8, t.pos.z, v.x, v.y, v.z, c.0, c.1, c.2)
                }
            }
        }

        dust.update(dt, eye: eye, velocity: p.velocity)
        sfx.setAmbience(speed: playing ? speed : 0, skiing: playing && p.skiing, boosting: playing && p.boosting)

        if playing && p.outOfBounds && !warnedBounds { hud.toast("Edge of the arena — turning you back", seconds: 2.5) }
        warnedBounds = p.outOfBounds
    }

    private func updateView(_ dt: Double, _ alpha: Double) {
        let world = self.world!
        let p = world.player
        let prev = world.prevOrigin
        // The eye is the orb, floating a fixed height over the contact point.
        camera.eye = Vec3(prev.x + (p.origin.x - prev.x) * alpha, prev.y + (p.origin.y - prev.y) * alpha + GLIDE_HOVER, prev.z + (p.origin.z - prev.z) * alpha)
        playTime += dt
        // View angles come straight from the hand: no interpolation, no added latency, and nothing
        // else ever turns, tilts or shakes the view.
        camera.yaw = input.yaw
        camera.pitch = input.pitch
        // The field of view follows the setting.
        camera.fovY = verticalFov(quake: settings.data.fov)
    }
}
