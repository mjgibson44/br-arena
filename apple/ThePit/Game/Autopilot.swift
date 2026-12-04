// Plays the game by itself, for automated checks: it skis at the nearest bot and shoots at it.
// Nothing here is used when a person is playing.

import Foundation

final class Autopilot {
    /// Decide this tick's input. (Looking is the game's Input's to hold, so that is turned too.)
    func drive(_ game: Game, _ cmd: inout UserCmd) {
        guard let w = game.world else { return }
        let p = w.player
        let input = game.input
        cmd.ski = true
        cmd.attack = false
        cmd.pulse = false
        cmd.burst = false
        if !w.playerUp {
            cmd.forward = 0
            cmd.right = 0
            cmd.boost = false
            return
        }
        let eye = Vec3(p.origin.x, p.origin.y + GLIDE_HOVER, p.origin.z)
        var nearest: Bot?
        var distance = Double.infinity
        for t in w.bots where t.alive {
            let d = eye.distance(to: t.pos)
            if d < distance {
                distance = d
                nearest = t
            }
        }

        var wantYaw = input.yaw
        var wantPitch = 0.0
        if let t = nearest {
            // Up close the repeater, further off the blast orb; either way, aimed where they will be.
            let close = distance < 55
            let def = w.weapons[close ? W_PULSE : W_BLAST]
            let (aim, _) = leadTarget(from: eye, at: t.pos, vel: t.vel, speed: def.speed, drop: def.drop)
            let d = aim - eye
            wantYaw = atan2(-d.x, -d.z)
            wantPitch = atan2(d.y, hyp(d.x, d.z))
            cmd.attack = !close && distance < 260
            cmd.pulse = close
        }
        // In a battle royale, staying on the ground comes first.
        let out = hyp(p.origin.x, p.origin.z)
        if w.royale && out > w.safeRadius() * 0.75 {
            wantYaw = atan2(p.origin.x, p.origin.z)
            wantPitch = 0
            cmd.attack = false
            cmd.pulse = false
        }

        var turn = wantYaw - input.yaw
        while turn > Double.pi { turn -= Double.pi * 2 }
        while turn < -Double.pi { turn += Double.pi * 2 }
        let most = 5 * TICK_DT
        let yaw = input.yaw + max(-most, min(most, turn))
        let pitch = input.pitch + max(-most, min(most, wantPitch - input.pitch))
        input.setView(yaw, pitch)
        cmd.yaw = yaw
        cmd.pitch = pitch
        cmd.forward = 1
        cmd.right = 0
        cmd.boost = Int(w.time / 2.5) % 2 == 0 && p.energy > 15
    }
}
