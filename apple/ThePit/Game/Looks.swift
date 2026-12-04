// Who looks like what. Everyone in a match has a colour and a shape of their own: the bots, which
// wear theirs, and you, whose shots are yours.

import Foundation

/// The polygons a body can be, in the order the particle shader numbers them.
let SHAPE_NAMES = ["triangle", "square", "diamond", "pentagon", "hexagon", "octagon"]

/// You are always orange: nobody else is.
let PLAYER_HEX: UInt32 = 0xff7a2a

let BOT_NAMES = ["Vega", "Orion", "Lyra", "Rigel", "Altair", "Sirius", "Deneb", "Mira", "Atlas", "Nova", "Zenith", "Halo", "Ember", "Quill", "Onyx"]

func botName(_ id: Int) -> String {
    BOT_NAMES[((id % BOT_NAMES.count) + BOT_NAMES.count) % BOT_NAMES.count]
}

/// Red, green and blue (0...1, as displayed) of a 0xRRGGBB colour.
func rgb(hex: UInt32) -> (r: Double, g: Double, b: Double) {
    (Double((hex >> 16) & 255) / 255, Double((hex >> 8) & 255) / 255, Double(hex & 255) / 255)
}

/// What a displayed (sRGB) component is as light, for the few effects that are lit rather than
/// written straight to the screen.
func srgbToLinear(_ c: Double) -> Double {
    c < 0.04045 ? c * 0.0773993808 : pow(c * 0.9478672986 + 0.0521327014, 2.4)
}

struct Look {
    var name: String
    /// 0xRRGGBB, as displayed.
    var hex: UInt32
    /// Which polygon its body is (an index into SHAPE_NAMES), or -1 for a plain round orb.
    var shape: Int

    var color: (r: Double, g: Double, b: Double) { rgb(hex: hex) }
}

/// A colour of the given hue (degrees), saturation and lightness, as 0xRRGGBB.
func hslHex(_ hue: Double, _ s: Double, _ l: Double) -> UInt32 {
    let h = (hue / 360).truncatingRemainder(dividingBy: 1)
    func channel(_ p: Double, _ q: Double, _ t0: Double) -> Double {
        var t = t0
        if t < 0 { t += 1 }
        if t > 1 { t -= 1 }
        if t < 1.0 / 6 { return p + (q - p) * 6 * t }
        if t < 0.5 { return q }
        if t < 2.0 / 3 { return p + (q - p) * 6 * (2.0 / 3 - t) }
        return p
    }
    let q = l <= 0.5 ? l * (1 + s) : l + s - l * s
    let p = 2 * l - q
    func byte(_ v: Double) -> UInt32 { UInt32(max(0, min(255, (v * 255).rounded()))) }
    return byte(channel(p, q, h + 1.0 / 3)) << 16 | byte(channel(p, q, h)) << 8 | byte(channel(p, q, h - 1.0 / 3))
}

/// Give every bot a colour and a shape. Colours are spread evenly round the wheel so that no two
/// are close; who gets which, and which polygon, is chance. The result is indexed by bot id.
func assignLooks(botCount: Int) -> [Look] {
    let n = botCount
    if n == 0 { return [] }
    let turn = Double.random(in: 0..<1)
    let order = Array(0..<n).shuffled()
    var looks: [Look] = []
    for i in 0..<n {
        // From green round to magenta: reds and yellows are left out with orange, being too like
        // it. Neighbours on the wheel take turns being deep and pale, so that close hues still tell apart.
        let hue = 95 + (turn + Double(order[i]) / Double(n)).truncatingRemainder(dividingBy: 1) * 225
        let hex = hslHex(hue, 0.95, order[i] % 2 == 1 ? 0.7 : 0.5)
        looks.append(Look(name: botName(i), hex: hex, shape: Int.random(in: 0..<SHAPE_NAMES.count)))
    }
    return looks
}
