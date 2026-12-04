// The Mac app: a window, the keyboard and the mouse.

#if os(macOS)
import AppKit
import MetalKit
import SwiftUI

/// Mouse movement is ignored for this long after the mouse is taken: the cursor being moved to the
/// middle of the window is not the hand moving.
private let CAPTURE_SETTLE = 0.15

/// Key codes, as the keyboard reports them (by position, not by what is printed on the key).
private enum KeyCode {
    static let a: UInt16 = 0
    static let s: UInt16 = 1
    static let d: UInt16 = 2
    static let w: UInt16 = 13
    static let p: UInt16 = 35
    static let enter: UInt16 = 36
    static let k: UInt16 = 40
    static let space: UInt16 = 49
    static let escape: UInt16 = 53
    static let shiftLeft: UInt16 = 56
    static let shiftRight: UInt16 = 60
    static let keypadEnter: UInt16 = 76
    static let left: UInt16 = 123
    static let right: UInt16 = 124
    static let down: UInt16 = 125
    static let up: UInt16 = 126

    static let held: [UInt16: Key] = [w: .w, a: .a, s: .s, d: .d, up: .up, down: .down, left: .left, right: .right, space: .space]
}

@main
final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private var window: NSWindow!
    private var game: Game!
    private var surface: GameSurface!
    private var metalView: MTKView!
    private var monitor: Any?
    private var mouseTaken = false
    private var ignoreMovesUntil = 0.0
    private var capture: Capture?

    static func main() {
        let app = NSApplication.shared
        let delegate = AppDelegate()
        app.delegate = delegate
        app.setActivationPolicy(.regular)
        app.run()
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        buildMenuBar()
        guard let device = MTLCreateSystemDefaultDevice() else { return fail("This Mac has no Metal device.") }
        do {
            game = try Game(device: device)
        } catch {
            return fail("The game could not start: \(error)")
        }

        let frame = NSRect(x: 0, y: 0, width: 1280, height: 720)
        window = NSWindow(contentRect: frame, styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        window.title = "The Pit"
        window.collectionBehavior = [.fullScreenPrimary]
        window.contentMinSize = NSSize(width: 800, height: 450)
        window.backgroundColor = .black
        window.acceptsMouseMovedEvents = true
        window.isReleasedWhenClosed = false
        window.delegate = self

        let container = NSView(frame: frame)
        container.wantsLayer = true
        metalView = MTKView(frame: frame)
        metalView.autoresizingMask = [.width, .height]
        surface = GameSurface(game: game) { view in view.window?.backingScaleFactor ?? 1 }
        surface.attach(metalView, framesPerSecond: NSScreen.main?.maximumFramesPerSecond ?? 60)
        container.addSubview(metalView)
        // The HUD and the menus, drawn over the game.
        let overlay = NSHostingView(rootView: OverlayView(hud: game.hud, menu: game.menu, settings: game.settings))
        overlay.frame = frame
        overlay.autoresizingMask = [.width, .height]
        container.addSubview(overlay)
        window.contentView = container
        window.center()

        game.onPlayingChanged = { [weak self] playing in
            if playing { self?.takeMouse() } else { self?.giveMouseBack() }
        }
        let kinds: NSEvent.EventTypeMask = [
            .keyDown, .keyUp, .flagsChanged, .mouseMoved, .leftMouseDragged, .rightMouseDragged, .otherMouseDragged, .leftMouseDown, .leftMouseUp, .rightMouseDown,
            .rightMouseUp,
        ]
        monitor = NSEvent.addLocalMonitorForEvents(matching: kinds) { [weak self] event in
            guard let self else { return event }
            return self.handle(event)
        }

        if let plan = Capture.Plan(arguments: CommandLine.arguments) {
            // An automated check: play by itself, and save pictures of what is on screen.
            metalView.framebufferOnly = false
            let capture = Capture(plan: plan, game: game, view: metalView)
            surface.afterFrame = { [weak capture] in capture?.tick() }
            self.capture = capture
        }

        game.load()
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    private func fail(_ message: String) {
        let alert = NSAlert()
        alert.messageText = "The Pit"
        alert.informativeText = message
        alert.runModal()
        NSApp.terminate(nil)
    }

    private func buildMenuBar() {
        let bar = NSMenu()
        let appItem = NSMenuItem()
        let appMenu = NSMenu()
        appMenu.addItem(withTitle: "About The Pit", action: #selector(NSApplication.orderFrontStandardAboutPanel(_:)), keyEquivalent: "")
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "Hide The Pit", action: #selector(NSApplication.hide(_:)), keyEquivalent: "h")
        appMenu.addItem(withTitle: "Quit The Pit", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appItem.submenu = appMenu
        bar.addItem(appItem)

        let windowItem = NSMenuItem()
        let windowMenu = NSMenu(title: "Window")
        windowMenu.addItem(withTitle: "Minimize", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
        let full = windowMenu.addItem(withTitle: "Enter Full Screen", action: #selector(NSWindow.toggleFullScreen(_:)), keyEquivalent: "f")
        full.keyEquivalentModifierMask = [.control, .command]
        windowItem.submenu = windowMenu
        bar.addItem(windowItem)
        NSApp.mainMenu = bar
        NSApp.windowsMenu = windowMenu
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    func applicationWillTerminate(_ notification: Notification) {
        giveMouseBack()
    }

    func applicationDidResignActive(_ notification: Notification) {
        if capture == nil { game?.setForeground(false) }
    }

    func applicationDidBecomeActive(_ notification: Notification) {
        game?.setForeground(true)
    }

    func windowDidResignKey(_ notification: Notification) {
        if capture == nil { game?.pause() }
    }

    // MARK: The mouse

    /// Hide the cursor and hold it still, so that the mouse turns the view however far it travels.
    private func takeMouse() {
        if mouseTaken || capture != nil { return }
        mouseTaken = true
        // Park it in the middle of the window first: a click then lands on the game, not beside it.
        if let screen = NSScreen.screens.first {
            let middle = window.convertPoint(toScreen: NSPoint(x: window.contentLayoutRect.midX, y: window.contentLayoutRect.midY))
            CGWarpMouseCursorPosition(CGPoint(x: middle.x, y: screen.frame.height - middle.y))
        }
        CGAssociateMouseAndMouseCursorPosition(0)
        NSCursor.hide()
        ignoreMovesUntil = CACurrentMediaTime() + CAPTURE_SETTLE
    }

    private func giveMouseBack() {
        if !mouseTaken { return }
        mouseTaken = false
        CGAssociateMouseAndMouseCursorPosition(1)
        NSCursor.unhide()
    }

    // MARK: Events

    /// Every key and mouse event comes through here first. What the game uses is taken (nil is
    /// returned); the rest goes on to the menus and the system as usual.
    private func handle(_ e: NSEvent) -> NSEvent? {
        if e.window !== window { return e }
        let playing = game.state == .playing
        let input = game.input

        switch e.type {
        case .keyDown:
            // Leave the system's shortcuts alone.
            if e.modifierFlags.contains(.command) { return e }
            if e.keyCode == KeyCode.escape {
                if playing {
                    game.pause()
                    return nil
                }
                return game.menu.back() ? nil : e
            }
            if !playing {
                if (e.keyCode == KeyCode.enter || e.keyCode == KeyCode.keypadEnter) && game.menu.visible {
                    game.menu.primary()
                    return nil
                }
                return e
            }
            if e.isARepeat { return nil }
            if let key = KeyCode.held[e.keyCode] {
                input.key(key, down: true)
            } else if e.keyCode == KeyCode.p {
                input.onAction?(.pause)
            } else if e.keyCode == KeyCode.k {
                input.onAction?(.respawn)
            } else if e.keyCode == KeyCode.enter || e.keyCode == KeyCode.keypadEnter {
                input.onAction?(.restart)
            }
            return nil

        case .keyUp:
            if let key = KeyCode.held[e.keyCode] { input.key(key, down: false) }
            return playing ? nil : e

        case .flagsChanged:
            // Which shift it is comes in the key code; whether it is down, in the device's own bits.
            if e.keyCode == KeyCode.shiftLeft {
                input.key(.shiftLeft, down: e.modifierFlags.rawValue & 0x2 != 0)
            } else if e.keyCode == KeyCode.shiftRight {
                input.key(.shiftRight, down: e.modifierFlags.rawValue & 0x4 != 0)
            }
            return e

        case .mouseMoved, .leftMouseDragged, .rightMouseDragged, .otherMouseDragged:
            if !playing || !mouseTaken { return e }
            if CACurrentMediaTime() >= ignoreMovesUntil { input.mouseMoved(dx: Double(e.deltaX), dy: Double(e.deltaY)) }
            return nil

        case .leftMouseDown, .rightMouseDown:
            if !playing { return e }
            input.mouseButton(e.type == .leftMouseDown ? 0 : 1, down: true)
            return nil

        case .leftMouseUp, .rightMouseUp:
            input.mouseButton(e.type == .leftMouseUp ? 0 : 1, down: false)
            return playing ? nil : e

        default:
            return e
        }
    }
}
#endif
