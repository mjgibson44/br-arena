// What the player is asking for, whatever they are asking with.
//
// Looking is applied the instant the hand moves (not once per simulation tick) so the view never
// lags it; everything else is sampled into a UserCmd each tick. The keyboard and mouse (Mac) and
// game controllers (Mac and Apple TV) both end up here.

import Foundation

private let PITCH_LIMIT = 89 * Double.pi / 180
/// Degrees per mouse count at sensitivity 1.
private let M_YAW = 0.022
/// How long a fire press is remembered if the weapon isn't ready yet.
private let ATTACK_BUFFER = 0.15
/// A controller's stick at full tilt turns this fast (degrees per second) at the default sensitivity.
private let STICK_YAW = 230.0
private let STICK_PITCH = 150.0
private let STICK_DEAD = 0.14
private let DEFAULT_SENSITIVITY = 2.2

enum InputAction {
    case pause
    case respawn
    case restart
}

/// The keys that are gameplay state: which are held is all that matters.
enum Key: Hashable {
    case w, a, s, d
    case up, down, left, right
    case space
    case shiftLeft, shiftRight
}

/// A game controller, as last seen.
struct PadState {
    /// Left stick: -1...1, right and forwards positive.
    var moveX = 0.0
    var moveY = 0.0
    /// Right stick: -1...1, right and up positive.
    var lookX = 0.0
    var lookY = 0.0
    var boost = false
    var burst = false
    var fire = false
    var pulse = false
}

final class Input {
    var yaw = 0.0
    var pitch = 0.0
    /// True while the game should respond to input.
    var active = false
    /// The controller was the last thing touched (so prompts should name its buttons).
    private(set) var usingPad = false
    /// Keys and buttons that aren't gameplay state.
    var onAction: ((InputAction) -> Void)?

    private let settings: GameSettings
    private var held = Set<Key>()
    /// Order keys were pressed in, for last-pressed-wins on opposing directions.
    private var pressSeq = 0
    private var pressedAt: [Key: Int] = [:]
    private var fireHeld = false
    private var pulseHeld = false
    private var attackBuffer = 0.0
    private var pad = PadState()

    init(settings: GameSettings) {
        self.settings = settings
    }

    func releaseAll() {
        held.removeAll()
        pressedAt.removeAll()
        fireHeld = false
        pulseHeld = false
        attackBuffer = 0
        pad = PadState()
    }

    /// Called when a shot actually fires, so a buffered press isn't used twice.
    func consumeAttack() {
        attackBuffer = 0
    }

    func setView(_ yaw: Double, _ pitch: Double) {
        self.yaw = yaw
        self.pitch = pitch
    }

    // MARK: Keyboard and mouse

    func key(_ key: Key, down: Bool) {
        if !down {
            held.remove(key)
            return
        }
        if !active || held.contains(key) { return }
        usingPad = false
        held.insert(key)
        pressSeq += 1
        pressedAt[key] = pressSeq
    }

    /// 0 is the main button (the blast orb), 1 the other (the repeater).
    func mouseButton(_ button: Int, down: Bool) {
        if !active {
            if !down {
                fireHeld = false
                pulseHeld = false
            }
            return
        }
        usingPad = false
        if button == 0 {
            fireHeld = down
            if down { attackBuffer = ATTACK_BUFFER }
        } else if button == 1 {
            pulseHeld = down
        }
    }

    /// The mouse moved by this many counts (right and down positive).
    func mouseMoved(dx: Double, dy: Double) {
        if !active { return }
        // A single absurd delta now and then is the cursor being repositioned, not the hand.
        if abs(dx) > 3000 || abs(dy) > 3000 { return }
        usingPad = false
        let s = settings.data.sensitivity * M_YAW * Double.pi / 180
        turn(-dx * s, -dy * s * (settings.data.invertY ? -1 : 1))
    }

    private func turn(_ dYaw: Double, _ dPitch: Double) {
        yaw += dYaw
        pitch += dPitch
        if pitch > PITCH_LIMIT { pitch = PITCH_LIMIT } else if pitch < -PITCH_LIMIT { pitch = -PITCH_LIMIT }
        if yaw > Double.pi { yaw -= Double.pi * 2 } else if yaw < -Double.pi { yaw += Double.pi * 2 }
    }

    // MARK: Controller

    /// Take the controller's state for this frame, and turn the view by its right stick.
    func setPad(_ state: PadState, dt: Double) {
        if !active {
            pad = PadState()
            return
        }
        if state.fire && !pad.fire { attackBuffer = ATTACK_BUFFER }
        pad = state

        func shaped(_ v: Double) -> Double {
            let m = abs(v)
            if m < STICK_DEAD { return 0 }
            // Fine near the middle, fast at the rim.
            let k = min(1, (m - STICK_DEAD) / (1 - STICK_DEAD))
            return (v < 0 ? -1 : 1) * k * (0.35 + 0.65 * k)
        }
        let lx = shaped(state.lookX)
        let ly = shaped(state.lookY)
        if lx != 0 || ly != 0 || abs(state.moveX) > 0.3 || abs(state.moveY) > 0.3 || state.boost || state.fire || state.pulse || state.burst { usingPad = true }
        if lx != 0 || ly != 0 {
            let scale = settings.data.sensitivity / DEFAULT_SENSITIVITY * Double.pi / 180 * dt
            turn(-lx * STICK_YAW * scale, ly * STICK_PITCH * scale * (settings.data.invertY ? -1 : 1))
        }
    }

    // MARK: Sampling

    /// Sample the current input state into a command for one simulation tick.
    func buildCmd(_ cmd: inout UserCmd, _ dt: Double) {
        var forward = axis(.w, .up, .s, .down)
        var right = axis(.d, .right, .a, .left)
        if forward == 0 && right == 0 {
            // The stick: all the way over well before the rim, and nothing near the middle.
            func shaped(_ v: Double) -> Double {
                let m = abs(v)
                if m < STICK_DEAD { return 0 }
                return (v < 0 ? -1 : 1) * min(1, (m - STICK_DEAD) / (0.85 - STICK_DEAD))
            }
            forward = shaped(pad.moveY)
            right = shaped(pad.moveX)
        }
        cmd.forward = forward
        cmd.right = right
        // You are always skiing: there is one movement key, and it is the booster.
        cmd.ski = true
        cmd.boost = held.contains(.space) || pad.boost
        cmd.burst = held.contains(.shiftLeft) || held.contains(.shiftRight) || pad.burst
        cmd.attack = fireHeld || pad.fire || attackBuffer > 0
        cmd.pulse = pulseHeld || pad.pulse
        cmd.yaw = yaw
        cmd.pitch = pitch
        if attackBuffer > 0 { attackBuffer -= dt }
    }

    /// +1 / -1 / 0 for a pair of opposing directions; the most recent press wins.
    private func axis(_ posA: Key, _ posB: Key, _ negA: Key, _ negB: Key) -> Double {
        let pos = max(heldSeq(posA), heldSeq(posB))
        let neg = max(heldSeq(negA), heldSeq(negB))
        if pos == 0 && neg == 0 { return 0 }
        return pos > neg ? 1 : -1
    }

    private func heldSeq(_ key: Key) -> Int {
        held.contains(key) ? (pressedAt[key] ?? 0) : 0
    }
}
