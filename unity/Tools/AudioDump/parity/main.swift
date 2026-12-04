// Plays AudioDump's scripts to the native version's synthesiser, and writes down what comes out.
//
//   play <script-dir> <out-dir>
//
// A script is one take of AudioDump's (unity/Tools/AudioDump/Program.cs): every call the game
// made and every block the audio system asked for, in order, with every number exact (a Double
// is written as its sixteen hexadecimal digits). For each <name>.txt this makes the same calls
// to Synth.swift, renders the same blocks, and writes <out-dir>/<name>.f32: the two ears side
// by side, 32-bit floats. AudioDump --ref then sets them against its own. See check.sh.

import Foundation

let arguments = CommandLine.arguments
guard arguments.count == 3 else {
    FileHandle.standardError.write("usage: play <script-dir> <out-dir>\n".data(using: .utf8)!)
    exit(2)
}
let scriptDir = URL(fileURLWithPath: arguments[1])
let outDir = URL(fileURLWithPath: arguments[2])

func play(_ text: String) -> [Float] {
    var synth = Synth()
    var out: [Float] = []
    var left = [Float](repeating: 0, count: 1 << 16)
    var right = [Float](repeating: 0, count: 1 << 16)
    for line in text.split(separator: "\n") {
        let words = line.split(separator: " ")
        func int(_ i: Int) -> Int { Int(words[i])! }
        func double(_ i: Int) -> Double { Double(bitPattern: UInt64(words[i], radix: 16)!) }
        func place(_ i: Int) -> Vec3 { Vec3(x: double(i), y: double(i + 1), z: double(i + 2)) }
        switch words[0] {
        case "synth": synth = Synth(sampleRate: Double(int(1)), seed: UInt64(words[2])!)
        case "render":
            let frames = int(1)
            left.withUnsafeMutableBufferPointer { l in
                right.withUnsafeMutableBufferPointer { r in
                    _ = synth.render(left: l.baseAddress!, right: r.baseAddress!, frames: frames)
                }
            }
            for i in 0..<frames {
                out.append(left[i])
                out.append(right[i])
            }
        case "listener": synth.setListener(pos: place(1), fwd: place(4))
        case "ambience": synth.setAmbience(speed: double(1), skiing: int(2) != 0, boosting: int(3) != 0)
        case "volume": synth.setVolume(double(1))
        case "fire": synth.fire(weapon: int(1))
        case "fireat": synth.fire(weapon: int(1), at: place(2))
        case "impact": synth.impact(weapon: int(1), at: place(2))
        case "hit": synth.hit(damage: double(1))
        case "kill": synth.kill()
        case "targetpop": synth.targetPop(at: place(1))
        case "pain": synth.pain()
        case "land": synth.land(speed: double(1))
        case "rush": synth.rush()
        case "respawn": synth.respawn()
        case "collapse": synth.collapse()
        case "life": synth.life()
        case "squad": synth.squad()
        case "down": synth.down()
        case "victory": synth.victory()
        default: fatalError("no such call: \(words[0])")
        }
    }
    return out
}

let names = try FileManager.default.contentsOfDirectory(atPath: scriptDir.path).filter { $0.hasSuffix(".txt") }.sorted()
for name in names {
    let text = try String(contentsOf: scriptDir.appendingPathComponent(name), encoding: .utf8)
    let samples = play(text)
    let data = samples.withUnsafeBufferPointer { Data(buffer: $0) }
    try data.write(to: outDir.appendingPathComponent(String(name.dropLast(4)) + ".f32"))
}
print("\(names.count) takes played to the native Synth")
