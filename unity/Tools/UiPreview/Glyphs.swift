// Draws letters with the system's own font, for UiPreview to set its pictures in: the same face
// the game asks Unity for on a Mac. Run by UiPreview itself:
//
//   swift Glyphs.swift <out-dir> <file-of-characters> <pixel-size>:<0 or 1 for bold> ...
//
// It writes glyphs.bin (each letter's pixels, a byte of coverage apiece, rows from the top) and
// glyphs.txt (a line for each: size, bold, character, width, height, left edge and top edge from
// the pen on the baseline, how far the pen moves on, and where in glyphs.bin its pixels start).

import CoreGraphics
import CoreText
import Foundation

let args = CommandLine.arguments
let out = args[1]
let chars = Array(try! String(contentsOfFile: args[2], encoding: .utf8).unicodeScalars)
var blob = Data()
var lines = ""
for spec in args.dropFirst(3) {
    let parts = spec.split(separator: ":")
    let size = Int(parts[0])!
    let bold = parts[1] == "1"
    let font = CTFontCreateWithName((bold ? "HelveticaNeue-Bold" : "HelveticaNeue") as CFString, CGFloat(size), nil)
    for ch in chars {
        var units = Array(String(ch).utf16)
        var glyphs = [CGGlyph](repeating: 0, count: units.count)
        guard CTFontGetGlyphsForCharacters(font, &units, &glyphs, units.count), glyphs[0] != 0 else { continue }
        var glyph = glyphs[0]
        var box = CGRect.zero
        CTFontGetBoundingRectsForGlyphs(font, .horizontal, &glyph, &box, 1)
        var advance = CGSize.zero
        CTFontGetAdvancesForGlyphs(font, .horizontal, &glyph, &advance, 1)
        let x0 = Int(floor(box.minX)) - 1
        let y0 = Int(floor(box.minY)) - 1
        let w = max(1, Int(ceil(box.maxX)) + 1 - x0)
        let h = max(1, Int(ceil(box.maxY)) + 1 - y0)
        var pixels = [UInt8](repeating: 0, count: w * h)
        if box.width > 0 && box.height > 0 {
            pixels.withUnsafeMutableBytes { buffer in
                let context = CGContext(
                    data: buffer.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w,
                    space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue)!
                context.setFillColor(gray: 1, alpha: 1)
                context.setShouldAntialias(true)
                context.setShouldSmoothFonts(false)
                var at = CGPoint(x: CGFloat(-x0), y: CGFloat(-y0))
                CTFontDrawGlyphs(font, &glyph, &at, 1, context)
            }
        }
        lines += "\(size) \(bold ? 1 : 0) \(ch.value) \(w) \(h) \(x0) \(y0 + h) \(advance.width) \(blob.count)\n"
        blob.append(contentsOf: pixels)
    }
}
try! blob.write(to: URL(fileURLWithPath: out + "/glyphs.bin"))
try! lines.write(toFile: out + "/glyphs.txt", atomically: true, encoding: .utf8)
