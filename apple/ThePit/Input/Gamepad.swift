// Game controllers, on the Mac and on Apple TV.
//
//   Left stick     steer                    Right stick    look
//   L2 or A        boost                    R2             blast orb
//   L1 or X        burst                    R1             pulse repeater (hold)
//   Y              respawn (deathmatch)     Menu           pause
//
// The controller is read once a frame rather than listened to, so that what the simulation is
// given is always what is held right now.

import Foundation
import GameController

final class Gamepad {
    /// What was pressed this frame that is not gameplay state.
    struct Presses {
        var menu = false
        var respawn = false
        /// A: the main button of whatever is on screen.
        var confirm = false
        /// B: back.
        var back = false
    }

    private var wasMenu = false
    private var wasY = false
    private var wasA = false
    private var wasB = false
    /// Told when a controller that can play the game is connected or goes away.
    var onChange: ((Bool) -> Void)?
    private var observers: [NSObjectProtocol] = []

    init() {
        let center = NotificationCenter.default
        for name in [Notification.Name.GCControllerDidConnect, Notification.Name.GCControllerDidDisconnect] {
            observers.append(center.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in self?.onChange?(self?.connected ?? false) })
        }
    }

    deinit {
        for o in observers { NotificationCenter.default.removeObserver(o) }
    }

    /// The controller to play with: the one last used, if it has two sticks, or else any that does.
    private var pad: GCExtendedGamepad? {
        if let current = GCController.current?.extendedGamepad { return current }
        for c in GCController.controllers() {
            if let g = c.extendedGamepad { return g }
        }
        return nil
    }

    /// Is there a controller the game can be played with? (The Siri Remote is not one: it has no sticks.)
    var connected: Bool { pad != nil }

    /// The controller's state now, and what has been pressed since the last call.
    func poll() -> (state: PadState, presses: Presses) {
        guard let g = pad else {
            // Nothing to play with, but a remote's Menu button still pauses.
            var p = Presses()
            let menu = GCController.controllers().contains { $0.microGamepad?.buttonMenu.isPressed ?? false }
            p.menu = menu && !wasMenu
            wasMenu = menu
            wasY = false
            wasA = false
            wasB = false
            return (PadState(), p)
        }
        var s = PadState()
        s.moveX = Double(g.leftThumbstick.xAxis.value)
        s.moveY = Double(g.leftThumbstick.yAxis.value)
        s.lookX = Double(g.rightThumbstick.xAxis.value)
        s.lookY = Double(g.rightThumbstick.yAxis.value)
        s.boost = g.leftTrigger.value > 0.25 || g.buttonA.isPressed
        s.burst = g.leftShoulder.isPressed || g.buttonX.isPressed
        s.fire = g.rightTrigger.value > 0.25
        s.pulse = g.rightShoulder.isPressed

        var p = Presses()
        let menu = g.buttonMenu.isPressed
        let y = g.buttonY.isPressed
        let a = g.buttonA.isPressed
        let b = g.buttonB.isPressed
        p.menu = menu && !wasMenu
        p.respawn = y && !wasY
        p.confirm = a && !wasA
        p.back = b && !wasB
        wasMenu = menu
        wasY = y
        wasA = a
        wasB = b
        return (s, p)
    }
}
