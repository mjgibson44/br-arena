// An automated check of the whole game, from its own pictures: start it with
//
//     "The Pit" -capture <folder> [-mode deathmatch|royale] [-seconds 20] [-seed 7] [-limit 2] [-overlay]
//
// and it waits for the arena, takes a picture of the menu, plays a match by itself (see Autopilot),
// taking pictures as it goes, pauses, takes one more, and quits. Each picture is the frame as it
// was drawn with the HUD and the menu laid over it, as it would be on screen.

#if os(macOS)
import AppKit
import ImageIO
import MetalKit
import SwiftUI
import UniformTypeIdentifiers

final class Capture {
    struct Plan {
        var folder: URL
        var mode = GameMode.deathmatch
        var seconds = 20.0
        var seed: UInt32?
        /// Also save what the window's overlay view drew, by itself (-overlay).
        var overlay = false
        /// Kills that win a deathmatch, to see a match end without playing a whole one (-limit).
        var limit: Int?

        init?(arguments: [String]) {
            guard let i = arguments.firstIndex(of: "-capture"), i + 1 < arguments.count else { return nil }
            folder = URL(fileURLWithPath: arguments[i + 1], isDirectory: true)
            func value(_ flag: String) -> String? {
                guard let k = arguments.firstIndex(of: flag), k + 1 < arguments.count else { return nil }
                return arguments[k + 1]
            }
            if let m = value("-mode"), let mode = GameMode(rawValue: m) { self.mode = mode }
            if let s = value("-seconds"), let seconds = Double(s) { self.seconds = max(4, seconds) }
            if let s = value("-seed"), let seed = UInt32(s) { self.seed = seed }
            overlay = arguments.contains("-overlay")
            if let s = value("-limit"), let limit = Int(s) { self.limit = max(1, limit) }
        }
    }

    private enum Stage {
        case loading
        case menu(since: Double)
        case playing(since: Double)
        case paused(since: Double)
        case done
    }

    private let plan: Plan
    private let game: Game
    private let view: MTKView
    private let autopilot = Autopilot()
    private var stage = Stage.loading
    /// Seconds into the match at which to take a picture.
    private var shots: [Double]
    private var pending = 0
    private var taken = 0

    init(plan: Plan, game: Game, view: MTKView) {
        self.plan = plan
        self.game = game
        self.view = view
        try? FileManager.default.createDirectory(at: plan.folder, withIntermediateDirectories: true)
        // A few early, while the opening is on screen, and then spread over the rest.
        var times = [0.6, 2.5]
        let rest = 5
        for k in 1...rest { times.append(2.5 + (plan.seconds - 2.5) * Double(k) / Double(rest)) }
        shots = times
        game.matchSeed = plan.seed
    }

    /// Called after every frame.
    func tick() {
        let now = CACurrentMediaTime()
        switch stage {
        case .loading:
            if game.state == .menu { stage = .menu(since: now) }
        case .menu(let since):
            if now - since > 1.5 && pending == 0 && taken == 0 { snap("menu") }
            if now - since > 2.2 && pending == 0 {
                game.settings.data.mode = plan.mode
                let pilot = autopilot
                game.autopilot = { game, cmd in pilot.drive(game, &cmd) }
                game.play()
                if let limit = plan.limit { game.world?.scoreLimit = limit }
                stage = .playing(since: now)
            }
        case .playing(let since):
            let t = now - since
            if let next = shots.first, t >= next {
                shots.removeFirst()
                snap(String(format: "play-%04.1fs", next))
            }
            if shots.isEmpty && pending == 0 {
                game.pause()
                stage = .paused(since: now)
            }
        case .paused(let since):
            if now - since > 0.6 && pending == 0 && taken > 0 {
                taken = -1
                snap("pause")
            }
            if now - since > 1.5 && pending == 0 {
                stage = .done
                print("[capture] done: \(plan.folder.path)")
                NSApp.terminate(nil)
            }
        case .done:
            break
        }
    }

    /// Take a picture of the next frame drawn.
    private func snap(_ name: String) {
        pending += 1
        game.renderer.capture = { [weak self] frame in
            guard let self else { return }
            // (Pictures are handed over on the main thread: see Renderer.grab.)
            MainActor.assumeIsolated { self.save(frame, name) }
            self.pending -= 1
            if self.taken >= 0 { self.taken += 1 }
        }
    }

    /// The frame with everything that is drawn over it, written out as a PNG.
    @MainActor private func save(_ frame: CGImage, _ name: String) {
        let size = view.bounds.size
        let w = frame.width
        let h = frame.height
        guard let space = CGColorSpace(name: CGColorSpace.sRGB),
            let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0, space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return }
        let whole = CGRect(x: 0, y: 0, width: w, height: h)
        ctx.draw(frame, in: whole)

        let overlay = ZStack {
            HudCanvas(model: game.hud, scale: Platform.hudScale)
            if game.menu.visible { MenuView(menu: game.menu, settings: game.settings) }
        }
        .frame(width: size.width, height: size.height)
        let renderer = ImageRenderer(content: overlay)
        renderer.scale = CGFloat(w) / max(1, size.width)
        renderer.isOpaque = false
        if let image = renderer.cgImage { ctx.draw(image, in: whole) }

        let url = plan.folder.appendingPathComponent("\(name).png")
        guard let out = ctx.makeImage(), let dest = CGImageDestinationCreateWithURL(url as CFURL, UTType.png.identifier as CFString, 1, nil) else { return }
        CGImageDestinationAddImage(dest, out, nil)
        if CGImageDestinationFinalize(dest) {
            print(String(format: "[capture] %@  %dx%d  %.2f ms a frame", url.lastPathComponent, w, h, game.hud.frameMs))
        }
        saveWindowOverlay(name)
    }

    /// What the window's own overlay view (the one a player sees) has drawn, by itself: a check that
    /// the HUD and menus really are on screen, not only in the composite above.
    @MainActor private func saveWindowOverlay(_ name: String) {
        guard plan.overlay, let host = view.superview?.subviews.last, host !== view,
            let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds)
        else { return }
        host.cacheDisplay(in: host.bounds, to: rep)
        guard let data = rep.representation(using: .png, properties: [:]) else { return }
        try? data.write(to: plan.folder.appendingPathComponent("\(name)-overlay.png"))
    }
}
#endif
