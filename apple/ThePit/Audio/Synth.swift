// The game's sound, made from nothing: there are no audio files. Each effect is a few oscillators
// and bursts of filtered noise with envelopes on them.
//
// The web version (src/audio/sfx.ts) builds every sound out of Web Audio nodes. This is the same
// arithmetic done by hand, so that a sound here is the sound there: oscillators with a pitch
// sweep, white noise through a swept two-pole filter, gains that rise in a straight line and die
// away exponentially, a panner for the ones out in the world, the three humming and rumbling
// layers of gliding, and a compressor over the lot. The numbers in the sounds themselves (at the
// bottom of this file) are the web version's, one for one.
//
// A Synth knows nothing of the audio hardware: it fills two buffers of floats when asked, which
// is all `Sfx` asks of it, and all a test needs in order to render a sound without playing it.
//
// Two threads meet here. The game calls the sounds, the listener and the ambience from its own
// thread; the audio system calls `render` from another, where nothing may wait or allocate. So
// every voice lives in a pool allocated once; the game only writes new voices into a small queue
// under a lock held for a few instructions, and `render` only *tries* that lock: on the rare
// block it does not get it, the new voices simply start one block later.

import Foundation

final class Synth: @unchecked Sendable {

    enum Wave: UInt8 { case sine, square, sawtooth, triangle }
    enum Filter: UInt8 { case lowpass, highpass, bandpass }

    // MARK: Limits

    /// Sounds out in the world further off than this are not played at all.
    private static let earshot = 320.0
    /// How many sounds out in the world may be going at once; past that, only ones this close are let in.
    private static let worldSounds = 18
    private static let worldSoundsNear = 70.0
    private static let worldSoundsHard = 28
    /// Roughly how long one of them lasts, for the count.
    private static let worldSoundTime = 0.35
    /// Sources keep running this many times their nominal duration so the decay finishes.
    private static let tail = 1.6

    /// Every voice there can be at once. A sound is two to five of them.
    private let poolSize = 128
    /// Voices handed over by the game and not yet picked up by the audio thread. (Room for every
    /// sound out in the world that may start at once, each at its fullest, and then some.)
    private let queueSize = 128
    /// The compressor looks this far ahead (frames; a power of two, more than 6 ms at any rate in use).
    private let delaySize = 4096

    // MARK: Pieces

    /// A second-order filter with the Web Audio API's BiquadFilterNode coefficients. (Note that
    /// its low-pass and high-pass take their Q in decibels, and its band-pass does not.)
    private struct Biquad {
        var b0 = 0.0, b1 = 0.0, b2 = 0.0, a1 = 0.0, a2 = 0.0
        var x1 = 0.0, x2 = 0.0, y1 = 0.0, y2 = 0.0

        /// `resonance` is Q as a plain ratio (see `Synth.resonance`).
        @inline(__always)
        mutating func set(_ kind: Filter, _ frequency: Double, _ resonance: Double, _ sampleRate: Double) {
            // Cutoff as a fraction of the highest frequency there is.
            var c = 2 * frequency / sampleRate
            if !(c > 0) { c = 0 } else if c > 1 { c = 1 }
            var p0 = 0.0, p1 = 0.0, p2 = 0.0, q1 = 0.0, q2 = 0.0
            let w = Double.pi * c
            switch kind {
            case .lowpass:
                if c >= 1 {
                    p0 = 1
                } else if c > 0 {
                    let alpha = sin(w) / (2 * resonance)
                    let cosw = cos(w)
                    let inv = 1 / (1 + alpha)
                    let beta = (1 - cosw) * 0.5
                    p0 = beta * inv
                    p1 = 2 * beta * inv
                    p2 = p0
                    q1 = -2 * cosw * inv
                    q2 = (1 - alpha) * inv
                }
            case .highpass:
                if c >= 1 {
                    // Nothing gets through.
                } else if c > 0 {
                    let alpha = sin(w) / (2 * resonance)
                    let cosw = cos(w)
                    let inv = 1 / (1 + alpha)
                    let beta = (1 + cosw) * 0.5
                    p0 = beta * inv
                    p1 = -2 * beta * inv
                    p2 = p0
                    q1 = -2 * cosw * inv
                    q2 = (1 - alpha) * inv
                } else {
                    p0 = 1
                }
            case .bandpass:
                if c > 0 && c < 1 {
                    if resonance > 0 {
                        let alpha = sin(w) / (2 * resonance)
                        let inv = 1 / (1 + alpha)
                        p0 = alpha * inv
                        p2 = -p0
                        q1 = -2 * cos(w) * inv
                        q2 = (1 - alpha) * inv
                    } else {
                        p0 = 1
                    }
                }
            }
            b0 = p0
            b1 = p1
            b2 = p2
            a1 = q1
            a2 = q2
        }

        @inline(__always)
        mutating func tick(_ x: Double) -> Double {
            let y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
            x2 = x1
            x1 = x
            y2 = y1
            y1 = y
            return y
        }
    }

    /// Q as the filter arithmetic wants it: a plain ratio for a band-pass, and for the other two
    /// the node's value read as decibels.
    private static func resonance(_ kind: Filter, _ q: Double) -> Double {
        kind == .bandpass ? max(0, q) : pow(10, q / 20)
    }

    /// One oscillator or one burst of noise, with its envelope: the `tone` and `burst` of the web version.
    private struct Voice {
        var live = false
        var noise = false
        var wave = Wave.sine
        var filter = Filter.lowpass
        /// Frames still to wait before it starts, frames played, and the frame its source stops at.
        var delay = 0
        var pos = 0
        var end = 0

        // Loudness: up in a straight line over the attack, then dying away exponentially.
        var gain = 0.0
        var attackFrames = 0.0
        var decayStart = 0
        var env = 0.0
        var decayMul = 1.0

        // Pitch of the oscillator, or cutoff of the filter: an exponential slide over the sound's
        // nominal length, then held. (`freqMul` is per frame for a tone and per filter update for a burst.)
        var freq = 0.0
        var freqEnd = 0.0
        var freqMul = 1.0
        var sweepEnd = 0

        var phase = 0.0
        var seed: UInt32 = 1
        var resonance = 1.0
        var biquad = Biquad()

        // Where it is in the world, if it is anywhere, and how loud that makes it in each ear.
        var spatial = false
        var placed = false
        var x = 0.0, y = 0.0, z = 0.0
        var refDistance = 1.0
        var gl = 1.0, gr = 1.0
    }

    /// The listener: where, and which way is to their right and above them.
    private struct Ear {
        var x = 0.0, y = 0.0, z = 0.0
        var rx = 1.0, ry = 0.0, rz = 0.0
        var ux = 0.0, uy = 1.0, uz = 0.0
    }

    /// What the continuous layers are heading for.
    private struct AmbienceTargets {
        var on = false
        var hum = 0.0
        var humFreq = 70.0
        var overFreq = 105.0
        var cutoff = 260.0
        var flutter = 7.0
        var boost = 0.0
        var boostTone = 0.0
    }

    /// The continuous layers of gliding: a fluttering hum over the ground, and the booster's rumble.
    private struct Ambience {
        var on = false
        var to = AmbienceTargets()
        // Where each has got to. (These are the values the web version's nodes are made with.)
        var hum = 0.0
        var humFreq = 70.0
        var overFreq = 105.0
        var cutoff = 260.0
        var flutter = 7.0
        var boost = 0.0
        var boostTone = 0.0
        // Oscillator phases: the hum and its overtone, the flutter, the booster's tone.
        var p1 = 0.0, p2 = 0.0, p3 = 0.0, p4 = 0.0
        var humFilter = Biquad()
        var boostFilter = Biquad()
        var seed: UInt32 = 0x9e37_79b9
        var step = 0
    }

    /// The Web Audio API's DynamicsCompressorNode, as Chromium and WebKit implement it: a detector
    /// that lets go slowly, a gain that follows it at the attack and release rates, a look-ahead
    /// of 6 ms, and make-up gain that depends only on the settings. It is here, rather than
    /// something simpler, because it shapes every sound: the make-up gain alone is +4.3 dB.
    private struct Compressor {
        // The curve: straight up to the threshold, a soft knee, then a constant ratio.
        var threshold = 0.0
        var kneeEnd = 0.0
        var kneeEndDb = 0.0
        var kneeEndOutDb = 0.0
        var slope = 0.0
        var k = 1.0
        var makeup = 1.0
        var attackFrames = 1.0
        var satReleaseFrames = 1.0
        var restRate = 0.0
        // Release time against how hard it is compressing: a quartic through four points.
        var kA = 0.0, kB = 0.0, kC = 0.0, kD = 0.0, kE = 0.0

        var detector = 1.0
        var gain = 1.0
        var maxAttackDiffDb = -1.0
        /// Where the gain is heading and how fast, worked out once per division of 32 frames.
        var wanted = 1.0
        var rate = 0.0
        var division = 0
        var read = 0
        var write = 0

        // Decibels per natural-log unit of level, and back. (Kept in the value itself so that
        // reading them on the audio thread is never a lazily-initialised global.)
        let dbPerLn = 8.685889638065035
        let lnPerDb = 0.11512925464970229

        init() {}

        init(sampleRate: Double, delay: Int) {
            // The settings the web version gives its compressor.
            let dbThreshold = -14.0, dbKnee = 12.0, ratio = 6.0, attack = 0.003, release = 0.18

            threshold = pow(10, dbThreshold / 20)
            slope = 1 / ratio
            kneeEndDb = dbThreshold + dbKnee
            kneeEnd = pow(10, kneeEndDb / 20)
            // The knee's sharpness is whatever makes it meet the ratio's slope where the knee ends.
            var lo = 0.1, hi = 10000.0
            k = 5
            for _ in 0..<15 {
                let x2 = kneeEnd * 1.001
                let m = (log(kneeCurve(x2)) - log(kneeCurve(kneeEnd))) / (log(x2) - log(kneeEnd))
                if m < slope { hi = k } else { lo = k }
                k = (lo * hi).squareRoot()
            }
            kneeEndOutDb = dbPerLn * log(kneeCurve(kneeEnd))
            makeup = pow(1 / saturate(1), 0.6)

            attackFrames = max(0.001, attack) * sampleRate
            satReleaseFrames = 0.0025 * sampleRate
            restRate = exp(2 / satReleaseFrames * lnPerDb) - 1
            let releaseFrames = release * sampleRate
            let y1 = releaseFrames * 0.09, y2 = releaseFrames * 0.16, y3 = releaseFrames * 0.42, y4 = releaseFrames * 0.98
            kA = 0.9999999999999998 * y1 + 1.8432219684323923e-16 * y2 - 1.9373394351676423e-16 * y3 + 8.824516011816245e-18 * y4
            kB = -1.5788320352845888 * y1 + 2.3305837032074286 * y2 - 0.9141194204840429 * y3 + 0.1623677525612032 * y4
            kC = 0.5334142869106424 * y1 - 1.272736789213631 * y2 + 0.9258856042207512 * y3 - 0.18656310191776226 * y4
            kD = 0.08783463138207234 * y1 - 0.1694162967925622 * y2 + 0.08588057951595272 * y3 - 0.00429891410546283 * y4
            kE = -0.042416883008123074 * y1 + 0.1115693827987602 * y2 - 0.09764676325265872 * y3 + 0.028494263462021576 * y4

            read = 0
            write = delay
        }

        @inline(__always)
        func kneeCurve(_ x: Double) -> Double {
            x < threshold ? x : threshold + (1 - exp(-k * (x - threshold))) / k
        }

        /// What a level comes out as.
        @inline(__always)
        func saturate(_ x: Double) -> Double {
            if x < kneeEnd { return kneeCurve(x) }
            let db = kneeEndOutDb + slope * (dbPerLn * log(x) - kneeEndDb)
            return exp(db * lnPerDb)
        }

        /// Nothing held down, nothing in flight.
        mutating func rest() {
            detector = 1
            gain = 1
            maxAttackDiffDb = -1
            wanted = 1
            rate = 0
            division = 0
        }

        mutating func beginDivision() {
            if !detector.isFinite { detector = 1 }
            // (The gain goes through a sine on its way out; this undoes that in advance.)
            let scaled = asin(detector) / (0.5 * Double.pi)
            wanted = scaled
            var diffDb = dbPerLn * log(gain / scaled)
            if scaled > gain {
                // Letting go: faster the more it is holding down.
                maxAttackDiffDb = -1
                if !diffDb.isFinite { diffDb = -1 }
                var x = diffDb < -12 ? -12 : (diffDb > 0 ? 0 : diffDb)
                x = 0.25 * (x + 12)
                let x2 = x * x
                let frames = kA + kB * x + kC * x2 + kD * x2 * x + kE * x2 * x2
                rate = exp(5 / frames * lnPerDb)
            } else {
                // Clamping down: at a rate set by the most it has had to in this attack.
                if !diffDb.isFinite { diffDb = 1 }
                if maxAttackDiffDb == -1 || maxAttackDiffDb < diffDb { maxAttackDiffDb = diffDb }
                let eff = maxAttackDiffDb < 0.5 ? 0.5 : maxAttackDiffDb
                rate = 1 - pow(0.25 / eff, 1 / attackFrames)
            }
        }
    }

    // MARK: State

    /// Frames a second. Fixed once sound is running.
    private(set) var sampleRate: Double

    // Shared between the two threads, and only touched with the lock held.
    private let lock: UnsafeMutablePointer<os_unfair_lock>
    private let queue: UnsafeMutablePointer<Voice>
    private var queued = 0
    private var accepting = true
    private var publishedClock = 0
    private var sharedVolume = 0.7
    private var sharedEar = Ear()
    private var sharedAmbience = AmbienceTargets()

    // The game's side only (with the lock held, so that it may be any thread).
    /// When each sound now playing out in the world will be done, by the audio clock.
    private var worldVoices: [Double] = []
    private var random: UInt64

    // The audio thread's side only.
    private let voices: UnsafeMutablePointer<Voice>
    private let staging: UnsafeMutablePointer<Voice>
    private let delayL: UnsafeMutablePointer<Float>
    private let delayR: UnsafeMutablePointer<Float>
    private var liveCount = 0
    private var clock = 0
    private var quietFrames = 0
    private var ear = Ear()
    private var ambience = Ambience()
    private var compressor = Compressor()
    private var volume = 0.7
    private var volumeTarget = 0.7
    // How far a smoothed value closes on its target each frame, for each of the time constants in use.
    private var volumeK = 0.0
    private var humK = 0.0
    private var glideK = 0.0
    private var boostK = 0.0
    private var humResonance = 1.0

    // MARK: Setting up

    init(sampleRate: Double = 48_000, seed: UInt64 = 0x2545_f491_4f6c_dd1d) {
        self.sampleRate = sampleRate
        random = seed
        lock = .allocate(capacity: 1)
        lock.initialize(to: os_unfair_lock())
        queue = .allocate(capacity: queueSize)
        queue.initialize(repeating: Voice(), count: queueSize)
        staging = .allocate(capacity: queueSize)
        staging.initialize(repeating: Voice(), count: queueSize)
        voices = .allocate(capacity: poolSize)
        voices.initialize(repeating: Voice(), count: poolSize)
        delayL = .allocate(capacity: delaySize)
        delayL.initialize(repeating: 0, count: delaySize)
        delayR = .allocate(capacity: delaySize)
        delayR.initialize(repeating: 0, count: delaySize)
        worldVoices.reserveCapacity(Synth.worldSoundsHard + 1)
        configure(sampleRate: sampleRate)
    }

    deinit {
        lock.deallocate()
        queue.deallocate()
        staging.deallocate()
        voices.deallocate()
        delayL.deallocate()
        delayR.deallocate()
    }

    /// Set the rate the sound is made at, and start from silence. Only ever call this while
    /// nothing is calling `render`: it is for before the audio starts.
    func configure(sampleRate rate: Double) {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        let sr = rate.isFinite && rate >= 8000 ? rate : 48_000
        sampleRate = sr
        queued = 0
        publishedClock = 0
        worldVoices.removeAll(keepingCapacity: true)

        var i = 0
        while i < poolSize {
            voices[i].live = false
            i += 1
        }
        liveCount = 0
        clock = 0
        quietFrames = Int(sr)
        memset(delayL, 0, delaySize * MemoryLayout<Float>.stride)
        memset(delayR, 0, delaySize * MemoryLayout<Float>.stride)
        compressor = Compressor(sampleRate: sr, delay: min(delaySize - 1, Int(0.006 * sr)))
        volume = sharedVolume
        volumeTarget = sharedVolume
        volumeK = 1 - exp(-1 / (0.02 * sr))
        humK = 1 - exp(-1 / (0.1 * sr))
        glideK = 1 - exp(-1 / (0.15 * sr))
        boostK = 1 - exp(-1 / (0.05 * sr))
        humResonance = Synth.resonance(.lowpass, 0.7)
        sharedAmbience = AmbienceTargets()
        ambience = Ambience()
        ambience.humFilter.set(.lowpass, 260, humResonance, sr)
        ambience.boostFilter.set(.lowpass, 240, Synth.resonance(.lowpass, 1.1), sr)
        ear = sharedEar
    }

    /// Whether sounds are taken at all. While they are not, every call to make one does nothing
    /// (and any waiting to start are dropped): for when there is no audio running to hear them.
    func setAccepting(_ on: Bool) {
        os_unfair_lock_lock(lock)
        accepting = on
        if !on { queued = 0 }
        os_unfair_lock_unlock(lock)
    }

    /// Overall loudness, 0 to 1. It is eased to, not jumped to.
    func setVolume(_ v: Double) {
        guard v.isFinite else { return }
        os_unfair_lock_lock(lock)
        sharedVolume = min(1, max(0, v))
        os_unfair_lock_unlock(lock)
    }

    /// Keep the listener at the camera so sounds out in the world come from where they are.
    func setListener(pos: Vec3, fwd: Vec3) {
        guard (pos.x + pos.y + pos.z + fwd.x + fwd.y + fwd.z).isFinite else { return }
        var e = Ear()
        e.x = pos.x
        e.y = pos.y
        e.z = pos.z
        // Right is forward × up, and up is always +Y; then the up that is square to both.
        let rl = (fwd.x * fwd.x + fwd.z * fwd.z).squareRoot()
        let fl = (fwd.x * fwd.x + fwd.y * fwd.y + fwd.z * fwd.z).squareRoot()
        if rl > 1e-9 && fl > 1e-9 {
            e.rx = -fwd.z / rl
            e.ry = 0
            e.rz = fwd.x / rl
            let fx = fwd.x / fl, fy = fwd.y / fl, fz = fwd.z / fl
            e.ux = -e.rz * fy
            e.uy = e.rz * fx - e.rx * fz
            e.uz = e.rx * fy
        } else {
            // Looking straight up or down: there is no left or right, and everything is in the middle.
            e.rx = 0
            e.uy = 0
        }
        os_unfair_lock_lock(lock)
        if accepting { sharedEar = e }
        os_unfair_lock_unlock(lock)
    }

    /// Continuous movement sound for gliding, set every frame: a fluttering hum while moving,
    /// higher and louder the faster you go, and the booster's rumble. Pass zero speed and false
    /// to fade everything out (paused, or not gliding).
    func setAmbience(speed: Double, skiing: Bool, boosting: Bool) {
        let speed = speed.isFinite ? speed : 0
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard accepting else { return }
        if !sharedAmbience.on {
            if speed <= 0 && !boosting { return } // nothing to play yet
            sharedAmbience.on = true
        }
        // (No rushing air: the web version's wind layer is left silent, so there is none here.)
        let h = min(1, speed / 80)
        sharedAmbience.hum = speed > 1 ? 0.02 + h * 0.075 : 0
        sharedAmbience.humFreq = 58 + h * 46
        sharedAmbience.overFreq = (58 + h * 46) * 2
        sharedAmbience.cutoff = 240 + h * 240
        sharedAmbience.flutter = 6 + h * 6
        sharedAmbience.boost = boosting ? 0.5 : 0
        sharedAmbience.boostTone = boosting ? 0.26 : 0
    }

    // MARK: - Rendering (the audio thread)

    /// Fill `frames` frames of each channel with what comes next. Returns true when that is
    /// pure silence. Never waits, never allocates.
    @discardableResult
    func render(left: UnsafeMutablePointer<Float>, right: UnsafeMutablePointer<Float>, frames: Int) -> Bool {
        guard frames > 0 else { return true }

        // Whatever the game has handed over since the last block.
        var staged = 0
        if os_unfair_lock_trylock(lock) {
            staged = queued
            if staged > 0 {
                memcpy(staging, queue, staged * MemoryLayout<Voice>.stride)
                queued = 0
            }
            publishedClock = clock
            volumeTarget = sharedVolume
            ear = sharedEar
            ambience.to = sharedAmbience
            os_unfair_lock_unlock(lock)
        }
        clock += frames
        var s = 0
        while s < staged {
            adopt(staging + s)
            s += 1
        }
        if !ambience.on && ambience.to.on { ambience.on = true }

        let bytes = frames * MemoryLayout<Float>.stride
        memset(left, 0, bytes)
        memset(right, 0, bytes)

        // (A voice can start and finish inside one long block, so "was there anything in this
        // block" is asked before the voices are played, not after.)
        let voiced = liveCount > 0 || staged > 0
        var live = 0
        if voiced {
            let e = ear
            var j = 0
            while j < poolSize {
                let vp = voices + j
                if vp.pointee.live {
                    play(vp, left, right, frames, e)
                    if vp.pointee.live { live += 1 }
                }
                j += 1
            }
        }
        liveCount = live
        let humming = renderAmbience(left, right, frames)

        if !voiced && !humming {
            // Once the compressor has had time to let go and empty its look-ahead, there is nothing to work out.
            if quietFrames >= Int(sampleRate) {
                compressor.rest()
                volume = volumeTarget
                return true
            }
            quietFrames += frames
        } else {
            quietFrames = 0
        }
        master(left, right, frames)
        return false
    }

    /// Put a new voice in the pool: in a free place if there is one, and otherwise in place of
    /// the one with the least left to play (which is the one that has died away the furthest).
    private func adopt(_ new: UnsafeMutablePointer<Voice>) {
        var pick = 0
        var least = Int.max
        var j = 0
        while j < poolSize {
            let v = voices + j
            if !v.pointee.live {
                pick = j
                break
            }
            let left = v.pointee.end - v.pointee.pos + v.pointee.delay
            if left < least {
                least = left
                pick = j
            }
            j += 1
        }
        voices[pick] = new.pointee
    }

    /// The correction that turns a sudden step (two high, upwards, at phase 0) into one with no
    /// more treble in it than the sample rate can carry.
    @inline(__always)
    private func blep(_ t: Double, _ dt: Double) -> Double {
        if t < dt {
            let x = t / dt
            return x + x - x * x - 1
        }
        if t > 1 - dt {
            let x = (t - 1) / dt
            return x * x + x + x + 1
        }
        return 0
    }

    /// The same for a corner, `x` samples away.
    @inline(__always)
    private func blamp(_ x: Double) -> Double {
        let a = 1 - x.magnitude
        return a > 0 ? a * a * a * (1.0 / 6.0) : 0
    }

    /// Add one voice's next `frames` frames to the mix.
    private func play(
        _ vp: UnsafeMutablePointer<Voice>, _ left: UnsafeMutablePointer<Float>, _ right: UnsafeMutablePointer<Float>,
        _ frames: Int, _ e: Ear
    ) {
        var v = vp.pointee
        var n = 0
        if v.delay > 0 {
            if v.delay >= frames {
                vp.pointee.delay = v.delay - frames
                return
            }
            n = v.delay
            v.delay = 0
        }

        // Where it is heard from: the Web Audio panner's 'equalpower' panning and 'inverse'
        // distance model, worked out afresh each block as the listener moves and eased across it.
        var gl = 1.0, gr = 1.0, dgl = 0.0, dgr = 0.0
        if v.spatial {
            let dx = v.x - e.x, dy = v.y - e.y, dz = v.z - e.z
            let d = (dx * dx + dy * dy + dz * dz).squareRoot()
            // How far round to the right it is, -1...1, once flattened into the listener's own horizontal.
            var side = 0.0
            if d > 1e-9 {
                let sx = dx / d, sy = dy / d, sz = dz / d
                let up = sx * e.ux + sy * e.uy + sz * e.uz
                let px = sx - up * e.ux, py = sy - up * e.uy, pz = sz - up * e.uz
                let pl = (px * px + py * py + pz * pz).squareRoot()
                if pl > 1e-9 { side = (px * e.rx + py * e.ry + pz * e.rz) / pl }
                if side > 1 { side = 1 } else if side < -1 { side = -1 }
            }
            let angle = (asin(side) + 0.5 * Double.pi) * 0.5
            let near = v.refDistance / (d > v.refDistance ? d : v.refDistance)
            let tl = cos(angle) * near, tr = sin(angle) * near
            if v.placed {
                gl = v.gl
                gr = v.gr
                dgl = (tl - gl) / Double(frames)
                dgr = (tr - gr) / Double(frames)
            } else {
                gl = tl
                gr = tr
                v.placed = true
            }
            v.gl = tl
            v.gr = tr
        }

        var stop = n + (v.end - v.pos)
        if stop > frames { stop = frames }
        let perFrame = 1 / sampleRate

        if v.noise {
            let sr = sampleRate
            while n < stop {
                // The filter follows its sweep every eight frames, which is far finer than can be heard.
                if v.pos & 7 == 0 {
                    var f = v.freqEnd
                    if v.pos < v.sweepEnd {
                        f = v.freq
                        v.freq = f * v.freqMul
                    }
                    v.biquad.set(v.filter, f, v.resonance, sr)
                }
                var chunk = n + 8 - (v.pos & 7)
                if chunk > stop { chunk = stop }
                while n < chunk {
                    var env = v.env
                    if v.pos < v.decayStart {
                        env = v.gain * Double(v.pos) / v.attackFrames
                    } else {
                        v.env = env * v.decayMul
                    }
                    v.seed ^= v.seed << 13
                    v.seed ^= v.seed >> 17
                    v.seed ^= v.seed << 5
                    let white = Double(Int32(bitPattern: v.seed)) * (1.0 / 2147483648.0)
                    let o = v.biquad.tick(white) * env
                    left[n] += Float(o * gl)
                    right[n] += Float(o * gr)
                    gl += dgl
                    gr += dgr
                    v.pos += 1
                    n += 1
                }
            }
        } else {
            let wave = v.wave
            while n < stop {
                var env = v.env
                if v.pos < v.decayStart {
                    env = v.gain * Double(v.pos) / v.attackFrames
                } else {
                    v.env = env * v.decayMul
                }
                let f = v.freq
                v.freq = v.pos < v.sweepEnd ? f * v.freqMul : v.freqEnd
                var dt = f * perFrame
                if dt > 0.25 { dt = 0.25 }
                let p = v.phase
                var o: Double
                // Each starts from zero and rises, as the Web Audio API's do. The square and the
                // sawtooth are 0.848 of full height, as they are there: its wavetables are
                // scaled so that the overshoot at their edges peaks at 1.
                switch wave {
                case .sine:
                    o = sin(2 * Double.pi * p)
                case .square:
                    o = p < 0.5 ? 1 : -1
                    o += blep(p, dt) - blep(p < 0.5 ? p + 0.5 : p - 0.5, dt)
                    o *= 0.848
                case .sawtooth:
                    let q = p < 0.5 ? p + 0.5 : p - 0.5
                    o = (2 * q - 1 - blep(q, dt)) * 0.848
                case .triangle:
                    o = p < 0.25 ? 4 * p : (p < 0.75 ? 2 - 4 * p : 4 * p - 4)
                    o += 8 * dt * (blamp((p - 0.75) / dt) - blamp((p - 0.25) / dt))
                }
                var next = p + dt
                if next >= 1 { next -= 1 }
                v.phase = next
                o *= env
                left[n] += Float(o * gl)
                right[n] += Float(o * gr)
                gl += dgl
                gr += dgr
                v.pos += 1
                n += 1
            }
        }

        if v.pos >= v.end { v.live = false }
        vp.pointee = v
    }

    /// Add the continuous layers to the mix. Returns whether there was anything of them to hear.
    private func renderAmbience(_ left: UnsafeMutablePointer<Float>, _ right: UnsafeMutablePointer<Float>, _ frames: Int) -> Bool {
        if !ambience.on { return false }
        var a = ambience
        let sr = sampleRate
        let humOn = a.hum != 0 || a.to.hum != 0
        let boostOn = a.boost != 0 || a.to.boost != 0 || a.boostTone != 0 || a.to.boostTone != 0

        if !humOn && !boostOn {
            // Silent, but the hum's pitch goes on gliding to wherever it is told, as it would if it could be heard.
            let g = 1 - exp(-Double(frames) / (0.15 * sr))
            a.humFreq += (a.to.humFreq - a.humFreq) * g
            a.overFreq += (a.to.overFreq - a.overFreq) * g
            a.cutoff += (a.to.cutoff - a.cutoff) * g
            a.flutter += (a.to.flutter - a.flutter) * g
            ambience = a
            return false
        }

        let perFrame = 1 / sr
        let twoPi = 2 * Double.pi
        let kHum = humK, kGlide = glideK, kBoost = boostK
        let res = humResonance
        var i = 0
        while i < frames {
            a.hum += (a.to.hum - a.hum) * kHum
            a.humFreq += (a.to.humFreq - a.humFreq) * kGlide
            a.overFreq += (a.to.overFreq - a.overFreq) * kGlide
            a.cutoff += (a.to.cutoff - a.cutoff) * kGlide
            a.flutter += (a.to.flutter - a.flutter) * kGlide
            a.boost += (a.to.boost - a.boost) * kBoost
            a.boostTone += (a.to.boostTone - a.boostTone) * kBoost

            var o = 0.0
            if humOn {
                // Two sines an octave apart through a low-pass that opens with speed, with a flutter on top.
                if a.step == 0 { a.humFilter.set(.lowpass, a.cutoff, res, sr) }
                a.step = (a.step + 1) & 7
                let tone = a.humFilter.tick(sin(twoPi * a.p1) + sin(twoPi * a.p2))
                o = tone * (0.65 + 0.18 * sin(twoPi * a.p3)) * a.hum
                a.p1 += a.humFreq * perFrame
                if a.p1 >= 1 { a.p1 -= 1 }
                a.p2 += a.overFreq * perFrame
                if a.p2 >= 1 { a.p2 -= 1 }
                a.p3 += a.flutter * perFrame
                if a.p3 >= 1 { a.p3 -= 1 }
            }
            if boostOn {
                // Low-passed noise over a deep steady tone.
                a.seed ^= a.seed << 13
                a.seed ^= a.seed >> 17
                a.seed ^= a.seed << 5
                let white = Double(Int32(bitPattern: a.seed)) * (1.0 / 2147483648.0)
                o += a.boostFilter.tick(white) * a.boost + sin(twoPi * a.p4) * a.boostTone
                a.p4 += 58 * perFrame
                if a.p4 >= 1 { a.p4 -= 1 }
            }
            let f = Float(o)
            left[i] += f
            right[i] += f
            i += 1
        }

        // A fade-out never quite arrives; call it done when it is far below hearing.
        if a.to.hum == 0 && a.hum < 1e-7 { a.hum = 0 }
        if a.to.boost == 0 && a.boost < 1e-7 { a.boost = 0 }
        if a.to.boostTone == 0 && a.boostTone < 1e-7 { a.boostTone = 0 }
        ambience = a
        return true
    }

    /// The end of the chain: the volume, the compressor, and a soft ceiling so that nothing can clip.
    private func master(_ left: UnsafeMutablePointer<Float>, _ right: UnsafeMutablePointer<Float>, _ frames: Int) {
        var c = compressor
        let dl = delayL, dr = delayR
        let mask = delaySize - 1
        var vol = volume
        let volTo = volumeTarget, volK = volumeK
        let halfPi = 0.5 * Double.pi

        var i = 0
        while i < frames {
            vol += (volTo - vol) * volK
            var l = Double(left[i]) * vol
            var r = Double(right[i]) * vol
            let la = l.magnitude, ra = r.magnitude
            let level = la > ra ? la : ra
            // (Nothing here should ever produce a number that is not one, or an absurd one; if
            // something did, it stops here rather than at the loudspeaker.)
            if !(level < 16) {
                l = 0
                r = 0
            }

            if c.division == 0 {
                c.beginDivision()
                c.division = 32
            }
            c.division -= 1

            // The detector listens to what is coming; what goes out is what came in 6 ms ago.
            dl[c.write] = Float(l)
            dr[c.write] = Float(r)
            var attenuation = 1.0
            var release = c.restRate
            if level >= c.threshold && level < 16 {
                attenuation = c.saturate(level) / level
                var db = -c.dbPerLn * log(attenuation)
                if db < 2 { db = 2 }
                release = exp(db / c.satReleaseFrames * c.lnPerDb) - 1
            }
            if attenuation > c.detector {
                c.detector += (attenuation - c.detector) * release
                if c.detector > 1 { c.detector = 1 }
            } else {
                c.detector = attenuation
            }
            if c.rate < 1 {
                c.gain += (c.wanted - c.gain) * c.rate
            } else {
                c.gain *= c.rate
                if c.gain > 1 { c.gain = 1 }
            }
            let g = (c.gain >= 1 ? 1 : sin(halfPi * c.gain)) * c.makeup

            left[i] = Float(ceiling(Double(dl[c.read]) * g))
            right[i] = Float(ceiling(Double(dr[c.read]) * g))
            c.read = (c.read + 1) & mask
            c.write = (c.write + 1) & mask
            i += 1
        }

        if (volTo - vol).magnitude < 1e-9 { vol = volTo }
        volume = vol
        compressor = c
    }

    /// Untouched up to 0.8 of full scale, then bent over so that it approaches full scale and
    /// never passes it. (A browser simply clips there. The compressor leaves little for this to do.)
    @inline(__always)
    private func ceiling(_ x: Double) -> Double {
        let a = x.magnitude
        if a <= 0.8 { return x }
        let y = 0.8 + 0.2 * tanh((a - 0.8) * 5)
        return x < 0 ? -y : y
    }

    // MARK: - Building blocks (the game's thread, lock held)

    /// Where a sound goes: straight to both ears, or out into the world at a position.
    private struct Out {
        var spatial = false
        var x = 0.0, y = 0.0, z = 0.0
        var refDistance = 1.0
    }

    /// Uniform in [0, 1).
    private func rand() -> Double {
        random &+= 0x9e37_79b9_7f4a_7c15
        var z = random
        z = (z ^ (z >> 30)) &* 0xbf58_476d_1ce4_e5b9
        z = (z ^ (z >> 27)) &* 0x94d0_49bb_1331_11eb
        z ^= z >> 31
        return Double(z >> 11) * (1.0 / 9007199254740992.0)
    }

    /// Output for a sound: nil if it is not to be played at all.
    private func out(_ at: Vec3? = nil, _ refDistance: Double = 6) -> Out? {
        guard accepting else { return nil }
        guard let at else { return Out() }
        // A match can have dozens of repeaters going at once, and every shot is several voices. So: nothing
        // that is too far off to matter, and only so many at a time, the near ones first.
        let dx = at.x - sharedEar.x, dy = at.y - sharedEar.y, dz = at.z - sharedEar.z
        let far = (dx * dx + dy * dy + dz * dz).squareRoot()
        if !(far < Synth.earshot) { return nil }
        let now = Double(publishedClock) / sampleRate
        while let first = worldVoices.first, first <= now { worldVoices.removeFirst() }
        if worldVoices.count >= Synth.worldSoundsHard || (worldVoices.count >= Synth.worldSounds && far > Synth.worldSoundsNear) {
            return nil
        }
        worldVoices.append(now + Synth.worldSoundTime)
        return Out(spatial: true, x: at.x, y: at.y, z: at.z, refDistance: max(1e-6, refDistance))
    }

    /// The part of a voice that tones and bursts share: when it starts and stops, how its
    /// loudness goes (quick attack, then a natural exponential decay that is about 40 dB down
    /// after `dur` seconds and inaudible by the time the source stops), and where it is.
    private func voice(_ o: Out, _ dur: Double, _ gain: Double, _ delay: Double, _ attack: Double) -> Voice {
        let sr = sampleRate
        var v = Voice()
        v.live = true
        v.delay = Int((max(0, delay) * sr).rounded())
        v.end = max(1, Int(((dur * Synth.tail + 0.02) * sr).rounded()))
        v.gain = gain
        v.attackFrames = max(0, attack) * sr
        v.decayStart = Int(v.attackFrames.rounded(.up))
        let decayFrames = max(1e-6, dur / 4.5) * sr
        v.decayMul = exp(-1 / decayFrames)
        // (The decay starts from the very top of the attack, wherever between two frames that falls.)
        v.env = gain * exp(-(Double(v.decayStart) - v.attackFrames) / decayFrames)
        v.sweepEnd = Int((dur * sr).rounded())
        v.spatial = o.spatial
        v.x = o.x
        v.y = o.y
        v.z = o.z
        v.refDistance = o.refDistance
        return v
    }

    private func enqueue(_ v: Voice) {
        if queued < queueSize {
            queue[queued] = v
            queued += 1
        }
    }

    /// Oscillator with a pitch sweep and a decaying envelope.
    private func tone(
        _ o: Out, _ type: Wave, _ f0: Double, _ f1: Double, _ dur: Double, _ gain: Double,
        _ delay: Double = 0, _ attack: Double = 0.003
    ) {
        var v = voice(o, dur, gain, delay, attack)
        v.wave = type
        v.freq = max(1, f0)
        v.freqEnd = max(1, f1)
        v.freqMul = exp(log(v.freqEnd / v.freq) / max(1, dur * sampleRate))
        enqueue(v)
    }

    /// Burst of filtered noise with a filter sweep and a decaying envelope.
    private func burst(
        _ o: Out, _ type: Filter, _ f0: Double, _ f1: Double, _ dur: Double, _ gain: Double,
        _ q: Double = 0.8, _ delay: Double = 0, _ attack: Double = 0.002
    ) {
        var v = voice(o, dur, gain, delay, attack)
        v.noise = true
        v.filter = type
        v.resonance = Synth.resonance(type, q)
        v.freq = max(1, f0)
        v.freqEnd = max(20, f1)
        v.freqMul = exp(log(v.freqEnd / v.freq) * 8 / max(1, dur * sampleRate))
        v.seed = UInt32(truncatingIfNeeded: UInt64(rand() * 4294967296.0)) | 1
        enqueue(v)
    }

    // MARK: - Weapons

    /// A weapon firing: your own (no position), or someone else's out in the world.
    func fire(weapon: Int, at: Vec3? = nil) {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = at != nil ? out(at, 30) : out() else { return }
        let jitter = 1 + (rand() - 0.5) * 0.06
        if weapon == W_BLAST {
            tone(o, .sine, 105, 30, 0.32, 0.95)
            burst(o, .bandpass, 900, 170, 0.46, 0.55, 0.7)
            burst(o, .highpass, 1900, 950, 0.06, 0.2)
        } else if weapon == W_PULSE {
            tone(o, .square, 760 * jitter, 180 * jitter, 0.09, 0.14)
            tone(o, .sine, 380 * jitter, 110, 0.08, 0.26)
            burst(o, .bandpass, 1900, 850, 0.04, 0.12, 1.2)
        }
    }

    func impact(weapon: Int, at: Vec3) {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        if weapon == W_BLAST {
            guard let o = out(at, 26) else { return }
            burst(o, .lowpass, 1600, 60, 1.2, 1.3, 0.6)
            tone(o, .sine, 78, 24, 0.7, 1.25)
            burst(o, .highpass, 1700, 600, 0.06, 0.4)
            burst(o, .bandpass, 340, 80, 0.8, 0.5, 0.5, 0.05)
        } else if weapon == W_PULSE {
            guard let o = out(at, 11) else { return }
            burst(o, .bandpass, 1400, 450, 0.1, 0.45, 1.5)
            tone(o, .sine, 330, 90, 0.1, 0.32)
        }
    }

    // MARK: - Feedback

    /// Hit confirmation. Bigger hits ring lower, so you can hear damage.
    func hit(damage: Double) {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        let f = damage >= 75 ? 540.0 : damage >= 45 ? 700.0 : damage >= 22 ? 880.0 : 1080.0
        tone(o, .triangle, f, f * 0.96, 0.1, 0.62, 0, 0.002)
        tone(o, .sine, f * 2, f * 1.9, 0.06, 0.2)
    }

    func kill() {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        tone(o, .triangle, 780, 780, 0.1, 0.5, 0.03)
        tone(o, .triangle, 1170, 1170, 0.18, 0.55, 0.11)
        tone(o, .sine, 1560, 1560, 0.24, 0.2, 0.11)
    }

    func targetPop(at: Vec3) {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out(at, 16) else { return }
        burst(o, .bandpass, 1800, 400, 0.22, 0.6, 0.8)
        tone(o, .sine, 300, 70, 0.22, 0.5)
    }

    func pain() {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        tone(o, .sawtooth, 130, 70, 0.14, 0.3)
        burst(o, .lowpass, 600, 200, 0.12, 0.3)
    }

    // MARK: - Movement

    func land(speed: Double) {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        let v = min(1, speed / 14)
        if !(v >= 0.12) { return }
        tone(o, .sine, 120, 46, 0.11, 0.25 + 0.5 * v)
        burst(o, .lowpass, 700, 180, 0.09, 0.12 + 0.3 * v)
    }

    /// The burst: a short rush of air.
    func rush() {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        burst(o, .bandpass, 500, 2600, 0.28, 0.5, 0.8, 0, 0.02)
        tone(o, .sine, 140, 320, 0.2, 0.3, 0, 0.01)
    }

    func respawn() {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        tone(o, .sine, 300, 900, 0.25, 0.25, 0, 0.03)
        burst(o, .bandpass, 800, 2400, 0.3, 0.14, 1, 0, 0.05)
    }

    // MARK: - Battle royale

    /// The ground has started to go: a low horn over a long rumble.
    func collapse() {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        tone(o, .sawtooth, 196, 185, 0.7, 0.22, 0, 0.04)
        tone(o, .sawtooth, 147, 139, 0.9, 0.22, 0.32, 0.04)
        burst(o, .lowpass, 220, 60, 2.6, 0.7, 0.7, 0, 0.3)
    }

    /// A life gained.
    func life() {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        tone(o, .triangle, 880, 880, 0.12, 0.3, 0.16)
        tone(o, .triangle, 1320, 1320, 0.22, 0.34, 0.26)
    }

    /// A whole team put out, by yours: three rising notes over a low thump.
    func squad() {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        tone(o, .sine, 90, 40, 0.5, 0.9)
        tone(o, .triangle, 392, 392, 0.2, 0.45, 0, 0.01)
        tone(o, .triangle, 523, 523, 0.2, 0.45, 0.12, 0.01)
        tone(o, .triangle, 784, 784, 0.7, 0.45, 0.24, 0.01)
        tone(o, .sine, 1568, 1568, 0.7, 0.14, 0.24, 0.01)
    }

    /// Shot down, or over the edge.
    func down() {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        tone(o, .sawtooth, 320, 60, 0.7, 0.4)
        burst(o, .lowpass, 900, 120, 0.8, 0.5, 0.7)
    }

    func victory() {
        os_unfair_lock_lock(lock)
        defer { os_unfair_lock_unlock(lock) }
        guard let o = out() else { return }
        tone(o, .triangle, 523, 523, 0.22, 0.42, 0, 0.01)
        tone(o, .triangle, 659, 659, 0.22, 0.42, 0.14, 0.01)
        tone(o, .triangle, 784, 784, 0.22, 0.42, 0.28, 0.01)
        tone(o, .triangle, 1047, 1047, 0.9, 0.42, 0.42, 0.01)
        tone(o, .sine, 1568, 1568, 0.9, 0.16, 0.42, 0.01)
    }
}
