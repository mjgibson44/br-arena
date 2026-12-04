// Picks the resolution to draw at so that the frame rate stays as high as the machine and the
// display allow.
//
// A display never shows more frames than it refreshes, so "as high as possible" means: reach the
// display's rate (or TARGET, if that is lower), and then spend whatever is left over on resolution.
// All this gets is the measured frame rate, so it finds out by trying: step the resolution down and
// see whether the frame rate rises; step it up and see whether it holds.

import Foundation

/// Resolutions it may choose, as fractions of full.
private let LADDER = [1, 0.9, 0.8, 0.7, 0.6, 0.5]
/// A frame rate above this is plenty: nothing is given up to go beyond it.
private let TARGET = 200.0
/// Measurements are compared with this much slack, as frame rates wobble.
private let HOLD = 0.94
private let GAIN = 1.05
/// Windows to wait between attempts to go back up, doubling each time one fails.
private let UP_WAIT = 8
private let DOWN_WAIT = 12
private let MAX_WAIT = 240
/// After this many fruitless tries at going lower, the ceiling is taken to be the display's.
private let DOWN_TRIES = 3

final class AutoScale {
    /// Current choice, as a fraction of full resolution.
    private(set) var scale = 1.0
    private var rung = 0
    /// Windows still to ignore after a change, while the new size settles in.
    private var settle = 0
    /// The best frame rate seen lately: the ceiling, as far as anyone can tell.
    private var cap = 0.0
    private var trial: (down: Bool, from: Int, fps: Double)?
    private var upWait = UP_WAIT
    private var nextUp = UP_WAIT
    private var downWait = DOWN_WAIT
    private var nextDown = 0
    private var downFailures = 0

    /// Take the average frame rate over the last measurement window (half a second or so).
    /// Returns true if `scale` changed.
    func update(_ fps: Double) -> Bool {
        if !(fps > 0) { return false }
        if settle > 0 {
            settle -= 1
            return false
        }
        cap = max(cap * 0.995, fps)
        let goal = min(TARGET, cap)
        let holding = fps >= goal * HOLD
        if nextUp > 0 { nextUp -= 1 }
        if nextDown > 0 { nextDown -= 1 }

        if let t = trial {
            trial = nil
            if t.down {
                if fps > t.fps * GAIN {
                    // Lower resolution bought frames: keep it, and keep going if still short.
                    downFailures = 0
                    downWait = DOWN_WAIT
                    return false
                }
                // It bought nothing, so resolution is not what limits the frame rate.
                downFailures += 1
                downWait = min(downWait * 2, MAX_WAIT)
                nextDown = downWait
                return go(t.from)
            }
            if fps >= t.fps * HOLD && holding {
                upWait = UP_WAIT
                nextUp = UP_WAIT
                return false
            }
            // Going back up cost frames: undo it, and wait longer before trying again.
            upWait = min(upWait * 2, MAX_WAIT)
            nextUp = upWait
            return go(t.from)
        }

        if !holding { downFailures = 0 }  // something changed: the old verdict no longer stands
        let short = !holding || fps < TARGET * HOLD
        if short && rung < LADDER.count - 1 && nextDown <= 0 && (!holding || downFailures < DOWN_TRIES) {
            trial = (true, rung, fps)
            return go(rung + 1)
        }
        if holding && rung > 0 && nextUp <= 0 {
            trial = (false, rung, fps)
            return go(rung - 1)
        }
        return false
    }

    private func go(_ to: Int) -> Bool {
        if to == rung { return false }
        rung = to
        scale = LADDER[to]
        settle = 1
        return true
    }
}
