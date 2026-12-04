// The game's sound effects, as the game sees them: one call per sound.
//
// All of the sound itself is in Synth.swift, which makes it out of arithmetic and knows nothing
// of the audio hardware. This is the other half: an AVAudioEngine with a single source node
// that asks the Synth for each block of samples, started when the player first presses Play (the
// web version's `unlock()`), paused and resumed with the game, and brought back up when the
// output device changes under it.
//
// Sound must never be able to stop the game. If the audio cannot be started — no output device,
// a session that will not activate — every call here simply does nothing, and the next `start()`
// tries again.
//
// Any thread may call any of this. The sounds go straight to the Synth, which keeps its own
// counsel; starting and stopping the engine is done under a lock.

import AVFoundation

final class Sfx: @unchecked Sendable {
    private let synth = Synth(seed: DispatchTime.now().uptimeNanoseconds)

    // Everything below is only touched with `state` held.
    private let state = NSLock()
    private var engine: AVAudioEngine?
    /// The game wants sound running: it has been started, and not suspended since.
    private var wanted = false
    private var observers: [NSObjectProtocol] = []

    init() {
        // Nothing is heard until the engine runs, so nothing is taken until then either.
        synth.setAccepting(false)
    }

    deinit {
        for o in observers { NotificationCenter.default.removeObserver(o) }
        engine?.stop()
    }

    // MARK: - Starting and stopping

    /// Start the audio if it is not running. Safe to call again and again (it is called on every Play).
    func start() {
        state.lock()
        defer { state.unlock() }
        wanted = true
        run()
    }

    /// Stop the audio clock: sounds in flight hang where they are until `resume()`.
    func suspend() {
        state.lock()
        defer { state.unlock() }
        wanted = false
        synth.setAccepting(false)
        if let engine, engine.isRunning { engine.pause() }
    }

    /// Carry on after `suspend()`. Does nothing if sound was never started.
    func resume() {
        state.lock()
        defer { state.unlock() }
        guard engine != nil else { return }
        wanted = true
        run()
    }

    /// 0 to 1.
    func setVolume(_ v: Double) {
        synth.setVolume(v)
    }

    /// Bring the engine up, building it first if need be, and let sounds through if that worked. (`state` held.)
    private func run() {
        if engine == nil { engine = build() }
        guard let engine else {
            synth.setAccepting(false)
            return
        }
        if !engine.isRunning {
            activateSession()
            guard Sfx.hasOutput(engine) else {
                synth.setAccepting(false)
                return
            }
            do {
                try engine.start()
            } catch {
                synth.setAccepting(false)
                return
            }
        }
        synth.setAccepting(true)
    }

    private func activateSession() {
        #if os(tvOS)
        let session = AVAudioSession.sharedInstance()
        try? session.setCategory(.ambient)
        try? session.setPreferredIOBufferDuration(0.005)
        try? session.setActive(true)
        #endif
    }

    /// Whether there is anything to play through. (Connecting or starting an engine with no
    /// output raises an exception that cannot be caught, so this is asked first, every time.)
    private static func hasOutput(_ engine: AVAudioEngine) -> Bool {
        let format = engine.outputNode.outputFormat(forBus: 0)
        return format.channelCount > 0 && format.sampleRate >= 8000 && format.sampleRate <= 384_000
    }

    /// Make the engine: the Synth, in stereo floats at the hardware's sample rate, into the main mixer.
    private func build() -> AVAudioEngine? {
        activateSession()
        let engine = AVAudioEngine()
        guard Sfx.hasOutput(engine) else { return nil }
        let rate = engine.outputNode.outputFormat(forBus: 0).sampleRate
        guard let format = AVAudioFormat(standardFormatWithSampleRate: rate, channels: 2) else { return nil }

        // (Nothing is rendering yet, which is the one time the Synth's rate may be set. If the
        // hardware's rate changes later, the Synth keeps this one and the mixer converts.)
        synth.configure(sampleRate: rate)
        let synth = self.synth
        let source = AVAudioSourceNode(format: format) { @Sendable (silence, _, frameCount, bufferList) -> OSStatus in
            let buffers = UnsafeMutableAudioBufferListPointer(bufferList)
            let frames = Int(frameCount)
            let bytes = frames * MemoryLayout<Float>.stride
            if buffers.count >= 2,
               let l = buffers[0].mData, let r = buffers[1].mData,
               Int(buffers[0].mDataByteSize) >= bytes, Int(buffers[1].mDataByteSize) >= bytes {
                let quiet = synth.render(
                    left: l.assumingMemoryBound(to: Float.self), right: r.assumingMemoryBound(to: Float.self), frames: frames)
                if quiet { silence.pointee = true }
            } else {
                // Not the two separate channels that were asked for: say nothing rather than guess.
                var i = 0
                while i < buffers.count {
                    if let p = buffers[i].mData { memset(p, 0, Int(buffers[i].mDataByteSize)) }
                    i += 1
                }
                silence.pointee = true
            }
            return noErr
        }
        engine.attach(source)
        engine.connect(source, to: engine.mainMixerNode, format: format)
        engine.prepare()
        observe(engine)
        return engine
    }

    /// The system stops the engine when the output changes (headphones, a display, AirPlay) and,
    /// on tvOS, when something else takes the audio: start it again when it can be.
    private func observe(_ engine: AVAudioEngine) {
        let centre = NotificationCenter.default
        observers.append(
            centre.addObserver(forName: .AVAudioEngineConfigurationChange, object: engine, queue: .main) { [weak self] _ in
                self?.recover()
            })
        #if os(tvOS)
        observers.append(
            centre.addObserver(forName: AVAudioSession.interruptionNotification, object: nil, queue: .main) { [weak self] note in
                let raw = note.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt
                if raw == AVAudioSession.InterruptionType.began.rawValue {
                    self?.synth.setAccepting(false)
                } else {
                    self?.recover()
                }
            })
        #endif
    }

    private func recover() {
        state.lock()
        defer { state.unlock() }
        if wanted { run() }
    }

    // MARK: - The listener and the continuous layers

    /// Keep the listener at the camera so positional sounds pan and attenuate.
    func setListener(pos: Vec3, fwd: Vec3) {
        synth.setListener(pos: pos, fwd: fwd)
    }

    /// Continuous movement sound for gliding, set every frame. Pass zero speed and false to fade
    /// everything out (paused, or not gliding).
    func setAmbience(speed: Double, skiing: Bool, boosting: Bool) {
        synth.setAmbience(speed: speed, skiing: skiing, boosting: boosting)
    }

    // MARK: - Weapons

    /// A weapon firing: your own (no position), or someone else's out in the world.
    func fire(weapon: Int, at: Vec3? = nil) {
        synth.fire(weapon: weapon, at: at)
    }

    func impact(weapon: Int, at: Vec3) {
        synth.impact(weapon: weapon, at: at)
    }

    // MARK: - Feedback

    /// Hit confirmation. Bigger hits ring lower, so you can hear damage.
    func hit(damage: Double) {
        synth.hit(damage: damage)
    }

    func kill() {
        synth.kill()
    }

    func targetPop(at: Vec3) {
        synth.targetPop(at: at)
    }

    func pain() {
        synth.pain()
    }

    // MARK: - Movement

    func land(speed: Double) {
        synth.land(speed: speed)
    }

    /// The burst: a short rush of air.
    func rush() {
        synth.rush()
    }

    func respawn() {
        synth.respawn()
    }

    // MARK: - Battle royale

    /// The ground has started to go: a low horn over a long rumble.
    func collapse() {
        synth.collapse()
    }

    /// A life gained.
    func life() {
        synth.life()
    }

    /// A whole team put out, by yours: three rising notes over a low thump.
    func squad() {
        synth.squad()
    }

    /// Shot down, or over the edge.
    func down() {
        synth.down()
    }

    func victory() {
        synth.victory()
    }
}
