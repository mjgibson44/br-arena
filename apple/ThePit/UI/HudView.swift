// The heads-up display, drawn over the game: one Canvas, repainted every frame from HudModel.
//
// Every length below is in the web version's CSS pixels and is multiplied by `scale` on its way to
// the screen (about 1 on a Mac, 1.5 on a television); where things sit is worked out from the size
// of the view the way the style sheet did it: so far in from a corner, or a fraction of the way across.

import SwiftUI

/// The HUD as an overlay: lay it over the game view, full size. It takes no touches or clicks.
struct HudView: View {
    let model: HudModel
    var scale: CGFloat = 1
    /// How far in from each edge of the screen things must keep (a television's overscan, a notch).
    /// Left nil, it is the safe area of wherever the view has been put (and on a television, at
    /// least the usual overscan margins: 60 points top and bottom, 80 at the sides).
    var insets: EdgeInsets?
    @State private var cache = HudDrawCache()

    init(model: HudModel, scale: CGFloat = 1, insets: EdgeInsets? = nil) {
        self.model = model
        self.scale = scale
        self.insets = insets
    }

    /// The margins to keep to when none are given: the safe area, and on a television never less
    /// than the overscan margins (which a view that has been told to ignore its safe area is not told about).
    private func margins(_ safe: EdgeInsets) -> EdgeInsets {
        #if os(tvOS)
        return EdgeInsets(top: max(safe.top, 60), leading: max(safe.leading, 80), bottom: max(safe.bottom, 60), trailing: max(safe.trailing, 80))
        #else
        return safe
        #endif
    }

    var body: some View {
        GeometryReader { geo in
            let safe = insets ?? margins(geo.safeAreaInsets)
            TimelineView(.animation) { timeline in
                HudCanvas(model: model, scale: scale, insets: safe, cache: cache, date: timeline.date)
            }
            .ignoresSafeArea()
        }
        .allowsHitTesting(false)
    }
}

/// One painting of the HUD as the model has it now. (HudView puts this in a timeline; on its own it
/// is a still, which is how it is rendered to an image.)
struct HudCanvas: View {
    let model: HudModel
    var scale: CGFloat = 1
    var insets = EdgeInsets()
    var cache = HudDrawCache()
    /// When this painting is for: only there so that a new frame is a new view.
    var date = Date.distantPast

    var body: some View {
        Canvas(opaque: false, colorMode: .nonLinear, rendersAsynchronously: false) { context, size in
            _ = date
            HudPainter(m: model, cache: cache, s: max(0.1, scale), size: size, insets: insets).draw(context)
        }
        .allowsHitTesting(false)
    }
}

// MARK: Colours

private enum HudPaint {
    static func rgba(_ r: Double, _ g: Double, _ b: Double, _ a: Double = 1) -> Color {
        Color(.sRGB, red: r / 255, green: g / 255, blue: b / 255, opacity: a)
    }

    static func hex(_ h: UInt32, _ a: Double = 1) -> Color {
        rgba(Double((h >> 16) & 255), Double((h >> 8) & 255), Double(h & 255), a)
    }

    static let text = hex(0xeef1f6)
    static let dim = hex(0x9aa3b2)
    static let accent = hex(0xff7a2a)
    static let black = Color.black
    static let white = Color.white
    static let panel = rgba(14, 16, 22, 0.62)
    static let panelEdge = rgba(255, 255, 255, 0.09)

    static let crossOutline = rgba(0, 0, 0, 0.55)
    static let ringOutline = rgba(0, 0, 0, 0.5)
    static let hitOutline = rgba(0, 0, 0, 0.6)
    static let hitKill = hex(0xff5647)

    static let vignette = Gradient(stops: [
        .init(color: rgba(255, 30, 20, 0), location: 0.45),
        .init(color: rgba(255, 30, 20, 0.75), location: 1),
    ])
    static let death = Gradient(colors: [rgba(40, 6, 8, 0.5), rgba(10, 4, 8, 0.86)])
    static let deathTitle = hex(0xff6a5c)
    static let deathSub = hex(0xe3e7ee)

    static let buff = hex(0xffd040)
    static let buffText = hex(0x1a1304)
    static let buffGlow = rgba(255, 208, 64, 0.6)

    static let raised = hex(0xffd76a)
    static let low = hex(0xff5647)

    static let pipBorder = rgba(255, 255, 255, 0.28)
    static let pipBack = rgba(8, 9, 14, 0.5)
    static let pipHeart = rgba(255, 255, 255, 0.22)
    static let pipGlow = rgba(255, 122, 42, 0.55)

    static let boostBack = rgba(10, 11, 16, 0.55)
    static let boost = hex(0x54d8ff)
    static let hpBack = rgba(10, 11, 16, 0.6)
    static let hpLow = hex(0xff3b30)

    static let tileBack = rgba(12, 13, 18, 0.8)
    static let tileBorder = rgba(255, 255, 255, 0.12)
    static let tileIcon = hex(0x6d7380)
    static let tileSweep = rgba(4, 5, 9, 0.78)
    static let tileReadyBorder = hex(0xffd2b0)
    static let tileReadyGlow = rgba(255, 122, 42, 0.75)
    static let tileReadyIcon = hex(0x1c0d03)
    static let tileReadySweep = rgba(30, 12, 2, 0.6)
    static let tileOverBack = rgba(40, 8, 6, 0.85)
    static let tileOverNum = hex(0xffb0a6)
    static let tileAlarm = rgba(255, 86, 71, 0.7)

    static let announceGlow = rgba(255, 122, 42, 0.6)

    static let feedShadow = rgba(0, 0, 0, 0.55)
    static let kfText = hex(0xc3cad6)
    static let kfEdge = rgba(255, 255, 255, 0.28)
    static let kfEdgeYou = hex(0x9dffa8)
    static let kfEdgeMe = hex(0xff8d80)
    static let kfGold = hex(0xffd34d)
    static let kfWordsOut = hex(0xffe27a)
    static let kfPlate = rgba(12, 14, 20, 0.8)
    static let kfPlateYou = rgba(22, 58, 34, 0.86)
    static let kfPlateMe = rgba(70, 20, 22, 0.86)
    static let kfFade = Gradient(colors: [rgba(12, 14, 20, 0), kfPlate])
    static let kfFadeYou = Gradient(colors: [rgba(22, 58, 34, 0), kfPlateYou])
    static let kfFadeMe = Gradient(colors: [rgba(70, 20, 22, 0), kfPlateMe])
    static let kfSweep = Gradient(stops: [
        .init(color: rgba(255, 255, 255, 0), location: 0.35),
        .init(color: rgba(255, 255, 255, 0.5), location: 0.5),
        .init(color: rgba(255, 255, 255, 0), location: 0.65),
    ])
    static let kfSweepYou = Gradient(stops: [
        .init(color: rgba(157, 255, 168, 0), location: 0.3),
        .init(color: rgba(157, 255, 168, 0.7), location: 0.5),
        .init(color: rgba(157, 255, 168, 0), location: 0.7),
    ])
    static let kfSweepMe = Gradient(stops: [
        .init(color: rgba(255, 141, 128, 0), location: 0.3),
        .init(color: rgba(255, 141, 128, 0.7), location: 0.5),
        .init(color: rgba(255, 141, 128, 0), location: 0.7),
    ])
    static let kfStrike = rgba(255, 211, 77, 0.85)
    static let kfNameShadow = rgba(0, 0, 0, 0.8)
    static let kfBlastGlow = rgba(255, 122, 42, 0.9)
    static let kfPulse = hex(0x3fe8ff)
    static let kfPulseGlow = rgba(63, 232, 255, 0.9)
    static let kfEdgeGlow = rgba(255, 211, 77, 0.8)
    static let kfTagText = hex(0x1c1505)
    static let kfSelfBack = rgba(255, 255, 255, 0.12)

    static let banner = rgba(12, 13, 19, 0.78)
    static let bannerEdge = rgba(255, 86, 71, 0.55)
    static let bannerEdgeWon = rgba(255, 215, 106, 0.7)
    static let bannerRule = rgba(255, 255, 255, 0.12)

    static let score = rgba(12, 13, 19, 0.45)
    static let scoreMe = rgba(255, 122, 42, 0.28)

    static let tagHealth = hex(0x8dffa6)
    static let nameTag = hex(0xf2f5fa)
}

// MARK: Type

/// A face from the style sheet: size in CSS pixels, weight, letter-spacing in ems.
private struct HudFont: Hashable {
    var size: CGFloat
    var weight: Font.Weight = .regular
    var tracking: CGFloat = 0
    var mono = false
}

private enum HudType {
    static let deathTitle = HudFont(size: 44, weight: .heavy, tracking: 0.16)
    static let deathSub = HudFont(size: 14, tracking: 0.06)
    static let deathCount = HudFont(size: 22, weight: .semibold, tracking: 0.08)
    static let buff = HudFont(size: 12, weight: .semibold, tracking: 0.14)
    static let selfValue = HudFont(size: 60, weight: .bold)
    static let smallLabel = HudFont(size: 10.5, tracking: 0.16)
    static let countValue = HudFont(size: 30, weight: .bold)
    static let tileNum = HudFont(size: 26, weight: .bold)
    static let tileKey = HudFont(size: 10, weight: .semibold, tracking: 0.1, mono: true)
    static let fps = HudFont(size: 12, mono: true)
    static let toast = HudFont(size: 13, tracking: 0.06)
    static let announceTitle = HudFont(size: 44, weight: .heavy, tracking: 0.14)
    static let announceSub = HudFont(size: 14, tracking: 0.1)
    static let kf = HudFont(size: 13, weight: .bold, tracking: 0.07)
    static let kfText = HudFont(size: 13, weight: .semibold, tracking: 0.04)
    static let kfTag = HudFont(size: 10, weight: .heavy, tracking: 0.14)
    static let bannerTitle = HudFont(size: 40, weight: .heavy, tracking: 0.16)
    static let bannerSub = HudFont(size: 14, tracking: 0.06)
    static let bannerHint = HudFont(size: 11.5, tracking: 0.1)
    static let statValue = HudFont(size: 24, weight: .heavy)
    static let statLabel = HudFont(size: 10.5, tracking: 0.14)
    static let statHead = HudFont(size: 10.5, weight: .semibold, tracking: 0.12)
    static let statCell = HudFont(size: 12.5)
    static let score = HudFont(size: 13)
    static let scoreBold = HudFont(size: 13, weight: .bold)
    static let dmg = HudFont(size: 19, weight: .bold)
    static let dmgKill = HudFont(size: 25, weight: .bold)
    static let tag = HudFont(size: 17, weight: .heavy, tracking: 0.04)
    static let nameTag = HudFont(size: 12, weight: .bold, tracking: 0.08)
}

/// How a browser sets a line of the system face: so far from the top of the line down to the
/// baseline, and so far again below it (each to a whole pixel). In CSS pixels.
@inline(__always) private func asc(_ px: CGFloat) -> CGFloat { (px * 0.952).rounded() }
@inline(__always) private func desc(_ px: CGFloat) -> CGFloat { (px * 0.241).rounded() }
@inline(__always) private func lineH(_ px: CGFloat) -> CGFloat { asc(px) + desc(px) }
/// Where the baseline falls in a line squeezed (or stretched) to `height`.
@inline(__always) private func baseIn(_ px: CGFloat, _ height: CGFloat) -> CGFloat { (height - lineH(px)) / 2 + asc(px) }

// MARK: What is kept from one frame to the next

private struct HudLabelKey: Hashable {
    var text: String
    var font: HudFont
}

/// A piece of text ready to draw: set, measured, and waiting for a colour.
private struct HudLabel {
    var text: GraphicsContext.ResolvedText
    var size: CGSize
    var baseline: CGFloat
    var width: CGFloat { size.width }
}

private struct HudFeedLayout {
    var w: CGFloat
    var h: CGFloat
    var plate: Path
    var stripe: Path
}

/// Text that has been set, colours, and shapes cut to size: all that would otherwise be made again
/// for every frame. Thrown away whenever the scale changes.
final class HudDrawCache {
    /// How many times the HUD has been painted with this.
    private(set) var paints = 0
    fileprivate var scale: CGFloat = -1
    fileprivate var displayScale: CGFloat = -1
    fileprivate var labels: [HudLabelKey: HudLabel] = [:]
    fileprivate var colors: [UInt32: Color] = [:]
    fileprivate var icons: [Int: Path] = [:]
    fileprivate var feed: [Int: HudFeedLayout] = [:]
    fileprivate var widths: [CGFloat] = []
    /// The shadow over each of the two tiles, and how much of the tile it was cut for.
    fileprivate var wedges = [Path(), Path()]
    fileprivate var wedgeDone = [-1.0, -1.0]

    init() {}

    fileprivate func prepare(scale: CGFloat, displayScale: CGFloat) {
        paints += 1
        if scale == self.scale && displayScale == self.displayScale { return }
        self.scale = scale
        self.displayScale = displayScale
        labels.removeAll(keepingCapacity: true)
        icons.removeAll(keepingCapacity: true)
        feed.removeAll(keepingCapacity: true)
        wedgeDone = [-1, -1]
    }

    fileprivate func color(_ hex: UInt32) -> Color {
        if let c = colors[hex] { return c }
        if colors.count > 256 { colors.removeAll(keepingCapacity: true) }
        let c = HudPaint.hex(hex)
        colors[hex] = c
        return c
    }
}

// MARK: Icons

/// The small pictures: a heart for a life in hand, a bolt for the burst, three orbs for the
/// repeater; for the kill feed, a blast going off and a ledge with a long way down beside it; and
/// the shape somebody is drawn as.
private enum HudIcon: Int {
    case heart, bolt, pulse, blastCore, blastRays, edgeLedge, edgeArrow
    case circle, triangle, square, diamond, pentagon, hexagon, octagon

    /// The glyph for a body's shape (an index into SHAPE_NAMES), or a circle for those with none: you.
    static func shape(_ index: Int) -> HudIcon {
        index >= 0 && index < 6 ? HudIcon(rawValue: HudIcon.triangle.rawValue + index)! : .circle
    }

    /// The side of the square the picture was drawn in.
    var box: CGFloat { rawValue >= HudIcon.circle.rawValue ? 20 : 24 }

    private static func polygon(_ shape: Int) -> Path {
        // triangle, square, diamond, pentagon, hexagon, octagon: as the particle shader numbers them.
        let sides = [3, 4, 4, 5, 6, 8][shape]
        // A corner points straight up, except on the square, which sits flat.
        let turn = shape == 1 ? Double.pi / 4 : 0
        let r = sides == 3 ? 8.6 : 8.0
        let cy = sides == 3 ? 11.4 : 10.0
        var p = Path()
        for i in 0..<sides {
            let a = turn + (Double(i) / Double(sides)) * Double.pi * 2
            let pt = CGPoint(x: 10 + sin(a) * r, y: cy - cos(a) * r)
            if i == 0 { p.move(to: pt) } else { p.addLine(to: pt) }
        }
        p.closeSubpath()
        return p
    }

    private static func make(_ icon: HudIcon) -> Path {
        var p = Path()
        switch icon {
        case .heart:
            p.move(to: CGPoint(x: 12, y: 20.5))
            p.addLine(to: CGPoint(x: 10.7, y: 19.3))
            p.addCurve(to: CGPoint(x: 3, y: 9.2), control1: CGPoint(x: 5.6, y: 14.7), control2: CGPoint(x: 3, y: 12.3))
            p.addCurve(to: CGPoint(x: 7.2, y: 5), control1: CGPoint(x: 3, y: 6.8), control2: CGPoint(x: 4.9, y: 5))
            p.addCurve(to: CGPoint(x: 10.8, y: 6.7), control1: CGPoint(x: 8.6, y: 5), control2: CGPoint(x: 9.9, y: 5.6))
            p.addLine(to: CGPoint(x: 12, y: 8))
            p.addLine(to: CGPoint(x: 13.2, y: 6.7))
            p.addCurve(to: CGPoint(x: 16.8, y: 5), control1: CGPoint(x: 14.1, y: 5.6), control2: CGPoint(x: 15.4, y: 5))
            p.addCurve(to: CGPoint(x: 21, y: 9.2), control1: CGPoint(x: 19.1, y: 5), control2: CGPoint(x: 21, y: 6.8))
            p.addCurve(to: CGPoint(x: 13.3, y: 19.3), control1: CGPoint(x: 21, y: 12.3), control2: CGPoint(x: 18.4, y: 14.7))
            p.closeSubpath()
        case .bolt:
            p.move(to: CGPoint(x: 13.5, y: 2))
            p.addLine(to: CGPoint(x: 5, y: 13.5))
            p.addLine(to: CGPoint(x: 10.5, y: 13.5))
            p.addLine(to: CGPoint(x: 9.5, y: 22))
            p.addLine(to: CGPoint(x: 19, y: 10))
            p.addLine(to: CGPoint(x: 13, y: 10))
            p.closeSubpath()
        case .pulse:
            p.addEllipse(in: CGRect(x: 5 - 2.2, y: 12 - 2.2, width: 4.4, height: 4.4))
            p.addEllipse(in: CGRect(x: 12 - 2.8, y: 12 - 2.8, width: 5.6, height: 5.6))
            p.addEllipse(in: CGRect(x: 19.5 - 3.4, y: 12 - 3.4, width: 6.8, height: 6.8))
        case .blastCore:
            p.addEllipse(in: CGRect(x: 12 - 4.4, y: 12 - 4.4, width: 8.8, height: 8.8))
        case .blastRays:
            let rays: [(CGFloat, CGFloat, CGFloat, CGFloat)] = [
                (12, 2.2, 0, 3.4), (12, 18.4, 0, 3.4), (2.2, 12, 3.4, 0), (18.4, 12, 3.4, 0),
                (5.1, 5.1, 2.4, 2.4), (16.5, 16.5, 2.4, 2.4), (5.1, 18.9, 2.4, -2.4), (16.5, 7.5, 2.4, -2.4),
            ]
            for r in rays {
                p.move(to: CGPoint(x: r.0, y: r.1))
                p.addLine(to: CGPoint(x: r.0 + r.2, y: r.1 + r.3))
            }
        case .edgeLedge:
            p.move(to: CGPoint(x: 2, y: 8.5))
            p.addLine(to: CGPoint(x: 10.5, y: 8.5))
            p.addLine(to: CGPoint(x: 10.5, y: 22))
        case .edgeArrow:
            p.move(to: CGPoint(x: 17, y: 3.5))
            p.addLine(to: CGPoint(x: 17, y: 15.5))
            p.move(to: CGPoint(x: 12.8, y: 11.3))
            p.addLine(to: CGPoint(x: 17, y: 15.5))
            p.addLine(to: CGPoint(x: 21.2, y: 11.3))
        case .circle:
            p.addEllipse(in: CGRect(x: 10 - 7.2, y: 10 - 7.2, width: 14.4, height: 14.4))
        case .triangle, .square, .diamond, .pentagon, .hexagon, .octagon:
            p = polygon(icon.rawValue - HudIcon.triangle.rawValue)
        }
        return p
    }

    /// Each picture as it was drawn, in its own square.
    static let base: [Path] = (0...HudIcon.octagon.rawValue).map { make(HudIcon(rawValue: $0)!) }
}

// MARK: Painting

private struct HudPainter {
    let m: HudModel
    let cache: HudDrawCache
    /// CSS pixels to points.
    let s: CGFloat
    let size: CGSize
    let insets: EdgeInsets

    private var W: CGFloat { size.width }
    private var H: CGFloat { size.height }

    func draw(_ ctx: GraphicsContext) {
        guard m.visible, W > 0, H > 0 else { return }
        cache.prepare(scale: s, displayScale: ctx.environment.displayScale)
        // (Back to front, in the order the page stacked them.)
        vignette(ctx)
        worldMarks(ctx)
        if !m.spectating {
            crosshair(ctx)
            hitMarker(ctx)
        }
        buff(ctx)
        death(ctx)
        selfCorner(ctx)
        status(ctx)
        boostTank(ctx)
        healthBar(ctx)
        tiles(ctx)
        fps(ctx)
        feed(ctx)
        toast(ctx)
        announce(ctx)
        banner(ctx)
    }

    // MARK: Tools

    /// Text set in one of the style sheet's faces, at this scale. Set once, and kept.
    private func label(_ text: String, _ f: HudFont, _ ctx: GraphicsContext) -> HudLabel {
        let key = HudLabelKey(text: text, font: f)
        if let l = cache.labels[key] { return l }
        if cache.labels.count > 600 { cache.labels.removeAll(keepingCapacity: true) }
        let px = f.size * s
        // (Figures are all one width, everywhere on the HUD, so nothing shuffles as they tick.)
        let font = Font.system(size: px, weight: f.weight, design: f.mono ? .monospaced : .default).monospacedDigit()
        var t = Text(text).font(font)
        if f.tracking != 0 { t = t.tracking(f.tracking * px) }
        let resolved = ctx.resolve(t)
        let box = resolved.measure(in: CGSize(width: 100_000, height: 100_000))
        let l = HudLabel(text: resolved, size: box, baseline: resolved.firstBaseline(in: box))
        cache.labels[key] = l
        return l
    }

    /// Draw a label with its baseline at `baseline`: its left end at x, or (align 0.5, 1) its middle or right end.
    private func put(_ l: HudLabel, _ ctx: GraphicsContext, x: CGFloat, baseline: CGFloat, align: CGFloat = 0, color: Color) {
        var t = l.text
        t.shading = .color(color)
        ctx.draw(t, at: CGPoint(x: x - l.size.width * align, y: baseline - l.baseline), anchor: .topLeading)
    }

    /// The same context, with everything drawn through it casting a shadow as a CSS shadow of that blur would.
    private func shadowed(_ ctx: GraphicsContext, _ color: Color = HudPaint.black, blur: CGFloat, y: CGFloat = 0) -> GraphicsContext {
        var c = ctx
        c.addFilter(.shadow(color: color, radius: blur * 0.5 * s, x: 0, y: y * s))
        return c
    }

    /// The same again for a CSS `filter: drop-shadow()`, whose blur is twice a text-shadow's of the same figure.
    private func dropShadowed(_ ctx: GraphicsContext, _ color: Color, blur: CGFloat, y: CGFloat = 0) -> GraphicsContext {
        shadowed(ctx, color, blur: blur * 2, y: y)
    }

    /// A glow round the outside of a shape (and none of it showing through the shape itself): a CSS box-shadow.
    private func glow(_ ctx: GraphicsContext, _ path: Path, _ color: Color, blur: CGFloat, opacity: Double = 1) {
        if blur <= 0 || opacity <= 0 { return }
        var c = ctx
        c.opacity *= opacity
        c.clip(to: path, options: .inverse)
        c.addFilter(.shadow(color: color, radius: blur * 0.5 * s, x: 0, y: 0, options: .shadowOnly))
        c.fill(path, with: .color(HudPaint.black))
    }

    /// One of the small pictures, cut to `px` points across. (Its top left corner is the origin.)
    private func icon(_ which: HudIcon, _ px: CGFloat) -> Path {
        let key = which.rawValue * 1_000_000 + Int((px * 100).rounded())
        if let p = cache.icons[key] { return p }
        let k = px / which.box
        let p = HudIcon.base[which.rawValue].applying(CGAffineTransform(scaleX: k, y: k))
        cache.icons[key] = p
        return p
    }

    private func fillIcon(_ ctx: GraphicsContext, _ which: HudIcon, x: CGFloat, y: CGFloat, px: CGFloat, color: Color) {
        var c = ctx
        c.translateBy(x: x, y: y)
        c.fill(icon(which, px), with: .color(color))
    }

    /// A rounded box filled with one colour and rimmed (inside its edge) with another.
    private func box(_ ctx: GraphicsContext, _ r: CGRect, radius: CGFloat, fill: Color, border: Color, width: CGFloat) {
        ctx.fill(Path(roundedRect: r, cornerRadius: radius), with: .color(fill))
        let half = width / 2
        ctx.stroke(Path(roundedRect: r.insetBy(dx: half, dy: half), cornerRadius: max(0, radius - half)), with: .color(border), lineWidth: width)
    }

    /// A gradient from the middle of the screen out to its corners, as wide and as tall as the screen is.
    private func fillOval(_ ctx: GraphicsContext, _ g: Gradient) {
        var c = ctx
        c.translateBy(x: W / 2, y: H / 2)
        c.scaleBy(x: 1, y: H / W)
        let reach = W / 2 * 2.0.squareRoot()
        c.fill(Path(CGRect(x: -W / 2, y: -W / 2, width: W, height: W)), with: .radialGradient(g, center: .zero, startRadius: 0, endRadius: reach))
    }

    // MARK: Red at the edges, on being hurt

    private func vignette(_ ctx: GraphicsContext) {
        let age = m.now - m.hurtAt
        guard m.hurtStrength > 0, age >= 0, age < 0.45 else { return }
        var c = ctx
        c.opacity = m.hurtStrength * (1 - hudEaseOut(age / 0.45))
        fillOval(c, HudPaint.vignette)
    }

    // MARK: Written over things in the world

    private func worldMarks(_ ctx: GraphicsContext) {
        // What each pickup is.
        for i in 0..<m.tagCount {
            let t = m.tags[i]
            let l = label(t.gold ? "2x" : "+100", HudType.tag, ctx)
            var c = shadowed(ctx, blur: 2, y: 1)
            c.addFilter(.shadow(color: HudPaint.black, radius: 2 * s))
            put(l, c, x: t.at.x, baseline: t.at.y - desc(17) * s, align: 0.5, color: t.gold ? HudPaint.buff : HudPaint.tagHealth)
        }
        // Who you are looking at.
        if m.nameTagShown && !m.nameTagText.isEmpty {
            let l = label(m.nameTagText, HudType.nameTag, ctx)
            var c = shadowed(ctx, blur: 2, y: 1)
            c.addFilter(.shadow(color: HudPaint.black, radius: 2 * s))
            put(l, c, x: m.nameTagAt.x, baseline: m.nameTagAt.y - desc(12) * s, align: 0.5, color: HudPaint.nameTag)
        }
        // What you have done to them.
        for n in m.numbers where n.shown {
            let l = label(n.text, n.killed ? HudType.dmgKill : HudType.dmg, ctx)
            var c = ctx
            c.opacity = n.opacity
            c.translateBy(x: n.at.x, y: n.at.y - (24 + CGFloat(n.rise)) * s)
            if n.scale != 1 { c.scaleBy(x: CGFloat(n.scale), y: CGFloat(n.scale)) }
            c.addFilter(.shadow(color: HudPaint.black, radius: 1 * s, x: 0, y: 1 * s))
            c.addFilter(.shadow(color: HudPaint.black, radius: 1.5 * s))
            var t = l.text
            t.shading = .color(cache.color(n.color))
            c.draw(t, at: .zero, anchor: .center)
        }
    }

    // MARK: Crosshair and hit marker

    private func crosshair(_ ctx: GraphicsContext) {
        let k = s * CGFloat(m.settings.crosshairSize)
        let cx = W / 2
        let cy = H / 2
        let color = cache.color(m.settings.crosshairColor)
        // A bar of the crosshair's colour with a pixel of dark all round it, so it shows against anything.
        func bar(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat) {
            ctx.fill(Path(CGRect(x: cx + (x - 1) * k, y: cy + (y - 1) * k, width: (w + 2) * k, height: (h + 2) * k)), with: .color(HudPaint.crossOutline))
            ctx.fill(Path(CGRect(x: cx + x * k, y: cy + y * k, width: w * k, height: h * k)), with: .color(color))
        }
        func ring(_ radius: CGFloat, _ width: CGFloat, _ c: Color) {
            ctx.stroke(Path(ellipseIn: CGRect(x: cx - radius * k, y: cy - radius * k, width: radius * 2 * k, height: radius * 2 * k)), with: .color(c), lineWidth: width * k)
        }
        switch m.settings.crosshairStyle {
        case .cross:
            bar(-1, -11, 2, 7)
            bar(4, -1, 7, 2)
            bar(-1, 4, 2, 7)
            bar(-11, -1, 7, 2)
            bar(-1, -1, 2, 2)
        case .circle:
            ring(10.5, 1, HudPaint.ringOutline)
            ring(9, 2, color)
            ring(7.5, 1, HudPaint.ringOutline)
            bar(-1, -1, 2, 2)
        case .dot:
            ctx.fill(Path(ellipseIn: CGRect(x: cx - 3 * k, y: cy - 3 * k, width: 6 * k, height: 6 * k)), with: .color(HudPaint.crossOutline))
            ctx.fill(Path(ellipseIn: CGRect(x: cx - 2 * k, y: cy - 2 * k, width: 4 * k, height: 4 * k)), with: .color(color))
        }
    }

    /// Four diagonal ticks about the crosshair, flashed on a hit: it jumps out, settles, and fades.
    private func hitMarker(_ ctx: GraphicsContext) {
        let killed = m.hitKilled
        let t = (m.now - m.hitAt) / (killed ? 0.42 : 0.24)
        guard t >= 0, t < 1 else { return }
        let p = hudEaseOut(t)
        var opacity = 1.0
        var grow = 1.0
        if p < 0.35 {
            let from = killed ? 1.5 : 1.15
            grow = from + (1 - from) * (p / 0.35)
        } else {
            let k = (p - 0.35) / 0.65
            opacity = 1 - k
            grow = 1 - 0.1 * k
        }
        let thick: CGFloat = killed ? 3 : 2.5
        let color = killed ? HudPaint.hitKill : HudPaint.white
        var c = ctx
        c.opacity = opacity
        c.translateBy(x: W / 2, y: H / 2)
        c.scaleBy(x: CGFloat(grow) * s, y: CGFloat(grow) * s)
        c.drawLayer { layer in
            // Each tick is 11 long, tucked into a corner of a 34 by 34 square and turned to point at the middle.
            for i in 0..<4 {
                let onLeft = i % 2 == 0
                let onTop = i < 2
                var tick = layer
                tick.translateBy(x: onLeft ? -11.5 : 11.5, y: onTop ? -13 + thick / 2 : 13 - thick / 2)
                tick.rotate(by: .degrees(onLeft == onTop ? 45 : -45))
                tick.fill(Path(CGRect(x: -6.5, y: -thick / 2 - 1, width: 13, height: thick + 2)), with: .color(HudPaint.hitOutline))
                tick.fill(Path(CGRect(x: -5.5, y: -thick / 2, width: 11, height: thick)), with: .color(color))
            }
        }
    }

    // MARK: What you are carrying, just above the tiles

    private func buff(_ ctx: GraphicsContext) {
        guard m.buffShown else { return }
        let l = label(m.buffText, HudType.buff, ctx)
        let w = l.width + 28 * s
        let h = (lineH(12) + 8) * s
        let r = CGRect(x: W / 2 - w / 2, y: H - (162 * s + insets.bottom) - h, width: w, height: h)
        let path = Path(roundedRect: r, cornerRadius: 4 * s)
        glow(ctx, path, HudPaint.buffGlow, blur: 14)
        ctx.fill(path, with: .color(HudPaint.buff))
        put(l, ctx, x: W / 2, baseline: r.minY + (4 + asc(12)) * s, align: 0.5, color: HudPaint.buffText)
    }

    // MARK: Shot down: what happened, and how long until you are back

    private func death(_ ctx: GraphicsContext) {
        guard m.deathShown else { return }
        fillOval(ctx, HudPaint.death)
        let subH: CGFloat = m.deathSub.isEmpty ? 0 : lineH(14)
        let total = lineH(44) + 8 + subH + 8 + 14 + lineH(22)
        var y = H / 2 - total * s / 2
        if !m.deathTitle.isEmpty {
            put(label(m.deathTitle, HudType.deathTitle, ctx), ctx, x: W / 2, baseline: y + asc(44) * s, align: 0.5, color: HudPaint.deathTitle)
        }
        y += (lineH(44) + 8) * s
        if !m.deathSub.isEmpty {
            put(label(m.deathSub, HudType.deathSub, ctx), ctx, x: W / 2, baseline: y + asc(14) * s, align: 0.5, color: HudPaint.deathSub)
        }
        y += (subH + 8 + 14) * s
        if !m.deathCount.isEmpty {
            put(label(m.deathCount, HudType.deathCount, ctx), ctx, x: W / 2, baseline: y + asc(22) * s, align: 0.5, color: HudPaint.text)
        }
    }

    // MARK: Bottom left: spare lives over your health

    private func selfCorner(_ ctx: GraphicsContext) {
        let left = 26 * s + insets.leading
        let bottom = H - (20 * s + insets.bottom)
        // The figure, in a line exactly as tall as its face, and HEALTH beside it on the same baseline.
        let top = bottom - 60 * s
        let base = top + baseIn(60, 60) * s
        let c = shadowed(ctx, blur: 4, y: 2)
        let value = label(m.healthText, HudType.selfValue, ctx)
        put(value, c, x: left, baseline: base, color: m.healthLow ? HudPaint.low : m.healthRaised ? HudPaint.raised : HudPaint.text)
        put(label("HEALTH", HudType.smallLabel, ctx), c, x: left + value.width + 10 * s, baseline: base, color: HudPaint.dim)

        guard m.royale else { return }
        // A heart in a ring for each life that can be held; lit for each one in hand.
        let d = 30 * s
        let y = top - 10 * s - d
        for i in 0..<max(0, m.lifeCap) {
            let on = i < m.lives
            let r = CGRect(x: left + CGFloat(i) * 38 * s, y: y, width: d, height: d)
            let ring = Path(ellipseIn: r)
            if on { glow(ctx, ring, HudPaint.pipGlow, blur: 10) }
            ctx.fill(ring, with: .color(HudPaint.pipBack))
            ctx.stroke(Path(ellipseIn: r.insetBy(dx: s, dy: s)), with: .color(on ? HudPaint.accent : HudPaint.pipBorder), lineWidth: 2 * s)
            fillIcon(ctx, .heart, x: r.midX - 8 * s, y: r.midY - 8 * s, px: 16 * s, color: on ? HudPaint.accent : HudPaint.pipHeart)
        }
    }

    // MARK: Top left: how many are left, or who is winning

    private func status(_ ctx: GraphicsContext) {
        let left = 26 * s + insets.leading
        let top = 20 * s + insets.top
        if m.royale {
            let c = shadowed(ctx, blur: 4, y: 2)
            let base = top + baseIn(30, 30) * s
            let name = label("ALIVE", HudType.smallLabel, ctx)
            put(name, c, x: left, baseline: base, color: HudPaint.dim)
            put(label(m.aliveText, HudType.countValue, ctx), c, x: left + name.width + 10 * s, baseline: base, color: HudPaint.text)
            return
        }
        guard !m.scoreLabel.isEmpty else { return }
        let c = shadowed(ctx, blur: 3, y: 1)
        put(label(m.scoreLabel, HudType.smallLabel, ctx), c, x: left, baseline: top + asc(10.5) * s, color: HudPaint.dim)
        let w = 190 * s
        let rowH = (lineH(13) + 6) * s
        var y = top + (lineH(10.5) + 4 + 4) * s
        for row in m.scoreCells {
            ctx.fill(Path(roundedRect: CGRect(x: left, y: y, width: w, height: rowH), cornerRadius: 4 * s), with: .color(row.me ? HudPaint.scoreMe : HudPaint.score))
            let base = y + (3 + asc(13)) * s
            let face = row.me ? HudType.scoreBold : HudType.score
            put(label(row.place, face, ctx), c, x: left + 8 * s, baseline: base, color: HudPaint.dim)
            let score = label(row.score, HudType.scoreBold, ctx)
            put(score, c, x: left + w - 8 * s, baseline: base, align: 1, color: HudPaint.text)
            // The name has what is left between the two, and is cut short if that is not enough.
            let name = label(row.name, face, ctx)
            let nameX = left + 28 * s
            let room = w - 8 * s - score.width - 8 * s - 28 * s
            if name.width > room {
                var clipped = c
                clipped.clip(to: Path(CGRect(x: nameX, y: y, width: max(0, room), height: rowH)))
                put(name, clipped, x: nameX, baseline: base, color: HudPaint.text)
            } else {
                put(name, c, x: nameX, baseline: base, color: HudPaint.text)
            }
            y += rowH + 4 * s
        }
    }

    // MARK: Down the left side: the booster's tank, filling from the bottom

    private func boostTank(_ ctx: GraphicsContext) {
        let h = 0.3 * H
        let r = CGRect(x: 24 * s + insets.leading, y: H / 2 - h / 2, width: 10 * s, height: h)
        let shape = Path(roundedRect: r, cornerRadius: 5 * s)
        ctx.fill(shape, with: .color(HudPaint.boostBack))
        let full = h * CGFloat(m.energyFrac)
        if full > 0 {
            var c = ctx
            c.clip(to: shape)
            c.fill(Path(CGRect(x: r.minX, y: r.maxY - full, width: r.width, height: full)), with: .color(HudPaint.boost))
        }
    }

    // MARK: Along the bottom, in the middle, half the screen wide: your health

    private func healthBar(_ ctx: GraphicsContext) {
        let h = 14 * s
        let r = CGRect(x: 0.25 * W, y: H - (22 * s + insets.bottom) - h, width: 0.5 * W, height: h)
        let shape = Path(roundedRect: r, cornerRadius: 7 * s)
        ctx.fill(shape, with: .color(HudPaint.hpBack))
        let full = r.width * CGFloat(max(0, min(1, m.healthShown)))
        if full > 0 {
            var c = ctx
            c.clip(to: shape)
            c.fill(Path(CGRect(x: r.minX, y: r.minY, width: full, height: h)), with: .color(m.healthLow ? HudPaint.hpLow : HudPaint.accent))
        }
    }

    // MARK: Above it: the burst and the repeater, a tile each that a shadow sweeps off as it comes back

    private func tiles(_ ctx: GraphicsContext) {
        let side = 78 * s
        let burstKey = label(m.burstLabel, HudType.tileKey, ctx)
        let pulseKey = label(m.pulseLabel, HudType.tileKey, ctx)
        let w0 = max(side, burstKey.width)
        let w1 = max(side, pulseKey.width)
        let keyH = lineH(10) * s
        let bottom = H - (50 * s + insets.bottom)
        let top = bottom - keyH - 5 * s - side
        let x0 = W / 2 - (w0 + 16 * s + w1) / 2
        // The burst: dark until it is back, with the seconds to go; then lit.
        tile(ctx, 0, x: x0 + w0 / 2, top: top, icon: .bolt, done: m.burstDone, ready: m.burstReady, over: false, busy: !m.burstReady, flipAt: m.burstFlipAt, num: m.burstText, key: burstKey)
        // The repeater: lit while it will fire, a shadow creeping round as it heats; locked out, red, when it has overheated.
        tile(ctx, 1, x: x0 + w0 + 16 * s + w1 / 2, top: top, icon: .pulse, done: m.heatDone, ready: !m.heatOver, over: m.heatOver, busy: m.heatOver, flipAt: m.heatFlipAt, num: m.heatText, key: pulseKey)
    }

    /// A tile is `ready` (lit, there to be used), or `over` (locked out), or neither (dark, on its way back).
    private func tile(
        _ ctx: GraphicsContext, _ index: Int, x: CGFloat, top: CGFloat, icon: HudIcon, done: Double, ready: Bool, over: Bool, busy: Bool, flipAt: Double, num: String,
        key: HudLabel
    ) {
        let side = 78 * s
        let r = CGRect(x: x - side / 2, y: top, width: side, height: side)
        let outer = Path(roundedRect: r, cornerRadius: 12 * s)
        // Lighting up or going dark, the rim and the glow take a moment to follow the rest. (Each
        // tile is only ever one of two things, so what it was is whatever it is not.)
        let settled = hudEase(min(1, max(0, (m.now - flipAt) / HUD_TILE_FADE)))
        if over {
            // The alarm: a red glow that swells and dies away, over and over.
            let phase = (m.now / 0.7).truncatingRemainder(dividingBy: 1)
            let k = hudEaseInOut(phase < 0.5 ? phase * 2 : (1 - phase) * 2)
            glow(ctx, outer, HudPaint.tileAlarm, blur: 16 * CGFloat(k), opacity: k)
        } else {
            glow(ctx, outer, HudPaint.tileReadyGlow, blur: 18, opacity: ready ? settled : 1 - settled)
        }
        ctx.fill(outer, with: .color(ready ? HudPaint.accent : over ? HudPaint.tileOverBack : HudPaint.tileBack))
        let rim = Path(roundedRect: r.insetBy(dx: s, dy: s), cornerRadius: 11 * s)
        let lit = HudPaint.tileReadyBorder
        let unlit = index == 0 ? HudPaint.tileBorder : HudPaint.low
        if settled < 1 {
            var was = ctx
            was.opacity = 1 - settled
            was.stroke(rim, with: .color(ready ? unlit : lit), lineWidth: 2 * s)
            var now = ctx
            now.opacity = settled
            now.stroke(rim, with: .color(ready ? lit : unlit), lineWidth: 2 * s)
        } else {
            ctx.stroke(rim, with: .color(ready ? lit : over ? HudPaint.low : HudPaint.tileBorder), lineWidth: 2 * s)
        }
        var ic = ctx
        if busy { ic.opacity = 0.22 }
        fillIcon(ic, icon, x: r.midX - 20 * s, y: r.midY - 20 * s, px: 40 * s, color: ready ? HudPaint.tileReadyIcon : over ? HudPaint.low : HudPaint.tileIcon)
        // The shadow: all of the tile at first, and less of it, clockwise from the top, as `done` goes to 1.
        if done < 0.9999 {
            var c = ctx
            let inner = r.insetBy(dx: 2 * s, dy: 2 * s)
            c.clip(to: Path(roundedRect: inner, cornerRadius: 10 * s))
            let shade = ready ? HudPaint.tileReadySweep : HudPaint.tileSweep
            if done <= 0 {
                c.fill(Path(inner), with: .color(shade))
            } else {
                // (Cut about the middle of the tile, and only again when there is more or less of it.)
                if cache.wedgeDone[index] != done {
                    let from = done * Double.pi * 2
                    let reach = side
                    var wedge = Path()
                    wedge.move(to: .zero)
                    let steps = max(1, Int(((Double.pi * 2 - from) / (Double.pi / 8)).rounded(.up)))
                    for i in 0...steps {
                        let a = from + (Double.pi * 2 - from) * Double(i) / Double(steps)
                        wedge.addLine(to: CGPoint(x: CGFloat(sin(a)) * reach, y: -CGFloat(cos(a)) * reach))
                    }
                    wedge.closeSubpath()
                    cache.wedges[index] = wedge
                    cache.wedgeDone[index] = done
                }
                c.translateBy(x: r.midX, y: r.midY)
                c.fill(cache.wedges[index], with: .color(shade))
            }
        }
        if !num.isEmpty {
            let l = label(num, HudType.tileNum, ctx)
            let line = lineH(26) * s
            put(l, shadowed(ctx, blur: 4, y: 1), x: r.midX, baseline: r.midY - line / 2 + asc(26) * s, align: 0.5, color: over ? HudPaint.tileOverNum : HudPaint.text)
        }
        put(key, shadowed(ctx, blur: 2, y: 1), x: r.midX, baseline: r.maxY + (5 + asc(10)) * s, align: 0.5, color: HudPaint.dim)
    }

    // MARK: Top right: frames per second

    private func fps(_ ctx: GraphicsContext) {
        guard m.settings.showFps, !m.fpsText.isEmpty else { return }
        let l = label(m.fpsText, HudType.fps, ctx)
        put(l, shadowed(ctx, blur: 2, y: 1), x: W - (22 * s + insets.trailing), baseline: 22 * s + insets.top + asc(12) * s, align: 1, color: HudPaint.dim)
    }

    // MARK: Top right, under that: who got whom

    // Each line is a slanted plate of dark glass that slams in from the right, catches a sweep of
    // light, and slides away again after a few seconds.

    private func feed(_ ctx: GraphicsContext) {
        guard !m.feed.isEmpty else { return }
        var shadow = ctx
        // (The plates are cut to their slant, so the shadow goes on all of them at once.)
        shadow.addFilter(.shadow(color: HudPaint.feedShadow, radius: 5 * s, x: 0, y: 2 * s))
        // (For anyone who has asked their Mac or their television for less motion, the lines just appear and fade.)
        let still = m.settings.reduceMotion || ctx.environment.accessibilityReduceMotion
        shadow.drawLayer { layer in
            let right = W - (16 * s + insets.trailing)
            var y = 46 * s + insets.top
            for line in m.feed {
                let lay = feedLayout(line, ctx)
                feedLine(layer, line, lay, right: right, y: y, still: still)
                y += lay.h + 5 * s
            }
        }
    }

    private func nameWidth(_ name: String, _ ctx: GraphicsContext) -> CGFloat {
        15 * s + label(name, HudType.kf, ctx).width
    }

    private func howWidth(_ line: HudFeedLine) -> CGFloat {
        if line.weapon >= 0 { return line.edge ? 36 * s : 19 * s }
        return 16 * s
    }

    private func tagWidth(_ text: String, _ ctx: GraphicsContext) -> CGFloat {
        label(text, HudType.kfTag, ctx).width + 11 * s
    }

    private func feedLayout(_ line: HudFeedLine, _ ctx: GraphicsContext) -> HudFeedLayout {
        if let l = cache.feed[line.id] { return l }
        if cache.feed.count > 24 { cache.feed.removeAll(keepingCapacity: true) }
        var w = 20 * s
        var inside = lineH(13) * s
        if line.isText {
            w += label(line.words, HudType.kfText, ctx).width
        } else {
            if let killer = line.killer { w += nameWidth(killer, ctx) + 9 * s }
            w += howWidth(line) + 9 * s + nameWidth(line.victim, ctx)
            if line.isSelf { w += 9 * s + tagWidth("SELF", ctx) }
            if line.eliminated { w += 9 * s + tagWidth("OUT", ctx) }
            inside = (line.weapon >= 0 ? 19 : 16) * s
        }
        w += 18 * s
        let h = inside + 10 * s
        var plate = Path()
        plate.move(to: CGPoint(x: 12 * s, y: 0))
        plate.addLine(to: CGPoint(x: w, y: 0))
        plate.addLine(to: CGPoint(x: w - 12 * s, y: h))
        plate.addLine(to: CGPoint(x: 0, y: h))
        plate.closeSubpath()
        // A bright stripe along the leading slant.
        var stripe = Path()
        stripe.move(to: CGPoint(x: 12 * s, y: 0))
        stripe.addLine(to: CGPoint(x: 17 * s, y: 0))
        stripe.addLine(to: CGPoint(x: 5 * s, y: h))
        stripe.addLine(to: CGPoint(x: 0, y: h))
        stripe.closeSubpath()
        let l = HudFeedLayout(w: w, h: h, plate: plate, stripe: stripe)
        cache.feed[line.id] = l
        return l
    }

    private func feedLine(_ ctx: GraphicsContext, _ line: HudFeedLine, _ lay: HudFeedLayout, right: CGFloat, y: CGFloat, still: Bool) {
        let age = m.now - line.born
        var opacity = 1.0
        var shift = 0.0
        var skew = 0.0
        var stretch = 1.0
        if age >= 6.4 {
            // Sliding away.
            let k = hudEaseIn(min(1, (age - 6.4) / 0.55))
            opacity = 1 - k
            shift = 40 * k
        } else if !still && age < 0.38 {
            // Slamming in: from the right, leaning into it, a little past where it stops, and back.
            let t = age / 0.38
            if t < 0.55 {
                let k = hudBezier(0.2, 1.45, 0.4, 1, t / 0.55)
                opacity = max(0, min(1, k))
                shift = 70 + (-7 - 70) * k
                skew = -14 + (3 + 14) * k
                stretch = 1.15 + (0.98 - 1.15) * k
            } else {
                let k = hudBezier(0.2, 1.45, 0.4, 1, (t - 0.55) / 0.45)
                shift = -7 + 7 * k
                skew = 3 - 3 * k
                stretch = 0.98 + 0.02 * k
            }
        }
        if opacity <= 0 { return }
        var c = ctx
        // (It moves about the middle of its right-hand end.)
        c.translateBy(x: right + CGFloat(shift) * s, y: y + lay.h / 2)
        if skew != 0 { c.concatenate(CGAffineTransform(a: 1, b: 0, c: CGFloat(tan(skew * Double.pi / 180)), d: 1, tx: 0, ty: 0)) }
        if stretch != 1 { c.scaleBy(x: CGFloat(stretch), y: 1) }
        c.translateBy(x: -lay.w, y: -lay.h / 2)
        if opacity < 1 {
            c.opacity = opacity
            c.drawLayer { layer in feedPlate(layer, line, lay, age: age, still: still) }
        } else {
            feedPlate(c, line, lay, age: age, still: still)
        }
    }

    /// One line of the feed, with its top left corner at the origin.
    private func feedPlate(_ ctx: GraphicsContext, _ line: HudFeedLine, _ lay: HudFeedLayout, age: Double, still: Bool) {
        var c = ctx
        c.clip(to: lay.plate)
        let w = lay.w
        let h = lay.h
        let fadeW = min(w, 22 * s)
        let plate = line.tone == .you ? HudPaint.kfPlateYou : line.tone == .me ? HudPaint.kfPlateMe : HudPaint.kfPlate
        let fade = line.tone == .you ? HudPaint.kfFadeYou : line.tone == .me ? HudPaint.kfFadeMe : HudPaint.kfFade
        c.fill(Path(CGRect(x: 0, y: 0, width: fadeW, height: h)), with: .linearGradient(fade, startPoint: .zero, endPoint: CGPoint(x: fadeW, y: 0)))
        c.fill(Path(CGRect(x: fadeW, y: 0, width: w - fadeW, height: h)), with: .color(plate))

        let mid = h / 2
        var x = 20 * s
        if line.isText {
            let color = line.tone == .you ? HudPaint.kfEdgeYou : line.tone == .me ? HudPaint.kfEdgeMe : line.tone == .out ? HudPaint.kfWordsOut : HudPaint.kfText
            put(label(line.words, HudType.kfText, ctx), c, x: x, baseline: mid + (asc(13) - lineH(13) / 2) * s, color: color)
        } else {
            if let killer = line.killer {
                x += feedName(c, killer, hex: line.killerColor, shape: line.killerShape, x: x, mid: mid, struck: false) + 9 * s
            }
            feedHow(c, line, x: x, mid: mid, age: age, still: still)
            x += howWidth(line) + 9 * s
            x += feedName(c, line.victim, hex: line.victimColor, shape: line.victimShape, x: x, mid: mid, struck: line.eliminated)
            if line.isSelf { x += 9 * s + feedTag(c, "SELF", plain: true, x: x + 9 * s, mid: mid, age: age, still: still) }
            if line.eliminated { x += 9 * s + feedTag(c, "OUT", plain: false, x: x + 9 * s, mid: mid, age: age, still: still) }
        }

        let edge = line.tone == .you ? HudPaint.kfEdgeYou : line.tone == .me ? HudPaint.kfEdgeMe : line.eliminated ? HudPaint.kfGold : HudPaint.kfEdge
        c.fill(lay.stripe, with: .color(edge))

        // The sweep of light across it as it lands.
        if !still && age > 0.1 && age < 0.75 {
            let k = hudEaseOut((age - 0.1) / 0.65)
            let tx = CGFloat(-1.1 + 2.2 * k) * w
            // (A hundred degrees: across, and a little down.)
            let dx: CGFloat = 0.9848
            let dy: CGFloat = 0.1736
            let half = (w * dx + h * dy) / 2
            let cx = tx + w / 2
            let sweep = line.tone == .you ? HudPaint.kfSweepYou : line.tone == .me ? HudPaint.kfSweepMe : HudPaint.kfSweep
            c.fill(
                Path(CGRect(x: tx, y: 0, width: w, height: h)),
                with: .linearGradient(sweep, startPoint: CGPoint(x: cx - dx * half, y: mid - dy * half), endPoint: CGPoint(x: cx + dx * half, y: mid + dy * half)))
        }
    }

    /// Somebody's shape and name, glowing in their own colour. Returns how wide that was.
    private func feedName(_ ctx: GraphicsContext, _ name: String, hex: UInt32, shape: Int, x: CGFloat, mid: CGFloat, struck: Bool) -> CGFloat {
        let color = cache.color(hex)
        var c = ctx
        // The one it happened to goes dim once it is all over for them.
        if struck { c.opacity *= 0.72 }
        fillIcon(dropShadowed(c, color, blur: 3), .shape(shape), x: x, y: mid - 5 * s, px: 10 * s, color: color)
        let l = label(name, HudType.kf, ctx)
        var tc = c
        tc.addFilter(.shadow(color: HudPaint.kfNameShadow, radius: 1 * s, x: 0, y: 1 * s))
        tc.addFilter(.shadow(color: color, radius: 5 * s))
        let base = mid + (asc(13) - lineH(13) / 2) * s
        put(l, tc, x: x + 15 * s, baseline: base, color: color)
        if struck {
            c.fill(Path(CGRect(x: x + 15 * s, y: base - 4.6 * s - s, width: l.width, height: 2 * s)), with: .color(HudPaint.kfStrike))
        }
        return 15 * s + l.width
    }

    /// How: the weapon, and a ledge if they went over the edge. It pops into place just after the line lands.
    private func feedHow(_ ctx: GraphicsContext, _ line: HudFeedLine, x: CGFloat, mid: CGFloat, age: Double, still: Bool) {
        var c = ctx
        if !still {
            let t = (age - 0.08) / 0.5
            if t < 1 {
                let k = t <= 0 ? 0 : hudBezier(0.2, 1.9, 0.4, 1, t)
                if k <= 0 { return }
                c.opacity *= min(1, k)
                let cx = x + howWidth(line) / 2
                c.translateBy(x: cx, y: mid)
                c.rotate(by: .degrees(-30 * (1 - k)))
                c.scaleBy(x: CGFloat(0.2 + 0.8 * k), y: CGFloat(0.2 + 0.8 * k))
                c.translateBy(x: -cx, y: -mid)
            }
        }
        var ix = x
        if line.weapon == W_BLAST {
            var g = dropShadowed(c, HudPaint.kfBlastGlow, blur: 5)
            g.translateBy(x: ix, y: mid - 9.5 * s)
            g.fill(icon(.blastCore, 19 * s), with: .color(HudPaint.accent))
            g.stroke(icon(.blastRays, 19 * s), with: .color(HudPaint.accent), style: StrokeStyle(lineWidth: 2.1 * 19 / 24 * s, lineCap: .round))
            ix += 20 * s
        } else if line.weapon == W_PULSE {
            fillIcon(dropShadowed(c, HudPaint.kfPulseGlow, blur: 5), .pulse, x: ix, y: mid - 9.5 * s, px: 19 * s, color: HudPaint.kfPulse)
            ix += 20 * s
        }
        if line.edge {
            var g = dropShadowed(c, HudPaint.kfEdgeGlow, blur: 4)
            g.translateBy(x: ix, y: mid - 8 * s)
            let width = 2.4 * 16 / 24 * s
            g.stroke(icon(.edgeLedge, 16 * s), with: .color(HudPaint.kfGold), style: StrokeStyle(lineWidth: width, lineCap: .butt, lineJoin: .round))
            g.stroke(icon(.edgeArrow, 16 * s), with: .color(HudPaint.kfGold), style: StrokeStyle(lineWidth: width, lineCap: .round, lineJoin: .round))
        }
    }

    /// SELF, or OUT: a small label that stamps down after the rest and flares. Returns how wide it is.
    private func feedTag(_ ctx: GraphicsContext, _ text: String, plain: Bool, x: CGFloat, mid: CGFloat, age: Double, still: Bool) -> CGFloat {
        let l = label(text, HudType.kfTag, ctx)
        let w = l.width + 11 * s
        let h = (lineH(10) + 2) * s
        var c = ctx
        // (The plain one has no glow of its own, but flares with the other all the same.)
        let restBlur: CGFloat = plain ? 0 : 10
        let restGlow = plain ? 0 : 0.6
        var blur = restBlur
        var shine = restGlow
        if !still {
            let t = (age - 0.25) / 0.9
            if t < 1 {
                let p = t <= 0 ? 0 : hudEaseOut(t)
                if p < 0.3 {
                    let k = p / 0.3
                    if k <= 0 { return w }
                    c.opacity *= k
                    let grow = CGFloat(1.8 - 0.8 * k)
                    c.translateBy(x: x + w / 2, y: mid)
                    c.scaleBy(x: grow, y: grow)
                    c.translateBy(x: -(x + w / 2), y: -mid)
                }
                let k = p < 0.45 ? p / 0.45 : 1 - (p - 0.45) / 0.55
                blur = restBlur + (18 - restBlur) * CGFloat(k)
                shine = restGlow + (1 - restGlow) * k
            }
        }
        let r = CGRect(x: x, y: mid - h / 2, width: w, height: h)
        let shape = Path(roundedRect: r, cornerRadius: 2 * s)
        glow(c, shape, HudPaint.kfGold, blur: blur, opacity: shine)
        c.fill(shape, with: .color(plain ? HudPaint.kfSelfBack : HudPaint.kfGold))
        put(l, c, x: x + 5 * s, baseline: r.minY + (1 + asc(10)) * s, color: plain ? HudPaint.kfText : HudPaint.kfTagText)
        return w
    }

    // MARK: A word from the game, a fifth of the way down

    private func toast(_ ctx: GraphicsContext) {
        let o = hudEase(m.toastFade)
        guard o > 0.002, !m.toastText.isEmpty else { return }
        let l = label(m.toastText, HudType.toast, ctx)
        let r = CGRect(x: W / 2 - (l.width + 34 * s) / 2, y: 0.2 * H, width: l.width + 34 * s, height: (lineH(13) + 16) * s)
        var c = ctx
        c.opacity = o
        box(c, r, radius: 6 * s, fill: HudPaint.panel, border: HudPaint.panelEdge, width: s)
        put(l, c, x: W / 2, baseline: r.minY + (8 + asc(13)) * s, align: 0.5, color: HudPaint.text)
    }

    // MARK: Something worth stopping for: big letters, and a line under them

    private func announce(_ ctx: GraphicsContext) {
        let t = (m.now - m.announceAt) / 3.2
        guard t >= 0, t < 1, !m.announceTitle.isEmpty else { return }
        let p = hudEaseOut(t)
        var opacity = 1.0
        var grow = 1.0
        if p < 0.08 {
            opacity = p / 0.08
            grow = 1.25 - 0.25 * opacity
        } else if p > 0.8 {
            opacity = 1 - (p - 0.8) / 0.2
        }
        let top = 0.27 * H
        let total = (lineH(44) + 6 + lineH(14)) * s
        var c = ctx
        c.opacity = opacity
        if grow != 1 {
            c.translateBy(x: W / 2, y: top + total / 2)
            c.scaleBy(x: CGFloat(grow), y: CGFloat(grow))
            c.translateBy(x: -W / 2, y: -(top + total / 2))
        }
        var tc = shadowed(c, blur: 4, y: 2)
        tc.addFilter(.shadow(color: HudPaint.announceGlow, radius: 9 * s))
        put(label(m.announceTitle, HudType.announceTitle, ctx), tc, x: W / 2, baseline: top + asc(44) * s, align: 0.5, color: HudPaint.accent)
        if !m.announceSub.isEmpty {
            put(label(m.announceSub, HudType.announceSub, ctx), shadowed(c, blur: 3, y: 1), x: W / 2, baseline: top + (lineH(44) + 6 + asc(14)) * s, align: 0.5, color: HudPaint.white)
        }
    }

    // MARK: How the match ended, across the middle of the upper screen

    private func banner(_ ctx: GraphicsContext) {
        guard m.bannerShown, !m.menuUp else { return }
        let title = label(m.bannerTitle, HudType.bannerTitle, ctx)
        let sub = label(m.bannerSub, HudType.bannerSub, ctx)
        let hint = label(m.bannerHint, HudType.bannerHint, ctx)
        var inner = max(title.width, sub.width, hint.width)
        var height = lineH(40) + 6 + lineH(14)

        // The headline numbers in a row, and the same by weapon in a table under them.
        let stats = m.bannerStats
        var tilesW: CGFloat = 0
        var tableW: CGFloat = 0
        let tileH = lineH(24) + lineH(16)
        let headH = lineH(10.5) + 4
        let rowH = lineH(12.5) + 6
        if let st = stats {
            for (i, t) in st.tiles.enumerated() {
                tilesW += max(label(t.value, HudType.statValue, ctx).width, label(t.label, HudType.statLabel, ctx).width)
                if i > 0 { tilesW += 26 * s }
            }
            cache.widths.removeAll(keepingCapacity: true)
            for (j, head) in st.columns.enumerated() {
                var w = head.isEmpty ? 0 : label(head, HudType.statHead, ctx).width
                for row in st.rows where j < row.count && !row[j].isEmpty {
                    w = max(w, label(row[j], HudType.statCell, ctx).width)
                }
                cache.widths.append(w + 20 * s)
                tableW += w + 20 * s
            }
            inner = max(inner, tilesW, tableW)
            height += 14 + 1 + 12
            if !st.tiles.isEmpty { height += tileH }
            if !st.columns.isEmpty { height += 14 + headH + CGFloat(st.rows.count) * rowH }
        }
        height += 12 + lineH(11.5)

        let w = inner + (88 + 2) * s
        let h = (height + 20 + 18 + 2) * s
        // (Centred three tenths of the way down, but never off the top of the screen.)
        let r = CGRect(x: W / 2 - w / 2, y: max(insets.top + 8 * s, 0.3 * H - h / 2), width: w, height: h)
        box(ctx, r, radius: 8 * s, fill: HudPaint.banner, border: m.bannerWon ? HudPaint.bannerEdgeWon : HudPaint.bannerEdge, width: s)

        let cx = W / 2
        var y = r.minY + 21 * s
        put(title, ctx, x: cx, baseline: y + asc(40) * s, align: 0.5, color: m.bannerWon ? HudPaint.raised : HudPaint.deathTitle)
        y += (lineH(40) + 6) * s
        put(sub, ctx, x: cx, baseline: y + asc(14) * s, align: 0.5, color: HudPaint.text)
        y += lineH(14) * s

        if let st = stats {
            y += 14 * s
            ctx.fill(Path(CGRect(x: cx - inner / 2, y: y, width: inner, height: s)), with: .color(HudPaint.bannerRule))
            y += 13 * s
            if !st.tiles.isEmpty {
                var x = cx - tilesW / 2
                for t in st.tiles {
                    let value = label(t.value, HudType.statValue, ctx)
                    let name = label(t.label, HudType.statLabel, ctx)
                    let tw = max(value.width, name.width)
                    put(value, ctx, x: x + tw / 2, baseline: y + asc(24) * s, align: 0.5, color: HudPaint.text)
                    put(name, ctx, x: x + tw / 2, baseline: y + (lineH(24) + asc(16)) * s, align: 0.5, color: HudPaint.dim)
                    x += tw + 26 * s
                }
                y += tileH * s
            }
            if !st.columns.isEmpty {
                y += 14 * s
                // The first column reads from the left; the rest are figures, and line up on the right.
                var x = cx - tableW / 2
                for (j, head) in st.columns.enumerated() {
                    let cw = cache.widths[j]
                    if !head.isEmpty {
                        let l = label(head, HudType.statHead, ctx)
                        put(l, ctx, x: j == 0 ? x + 10 * s : x + cw / 2, baseline: y + (2 + asc(10.5)) * s, align: j == 0 ? 0 : 0.5, color: HudPaint.dim)
                    }
                    var ry = y + headH * s
                    for row in st.rows {
                        if j < row.count && !row[j].isEmpty {
                            let l = label(row[j], HudType.statCell, ctx)
                            put(l, ctx, x: j == 0 ? x + 10 * s : x + cw - 10 * s, baseline: ry + (3 + asc(12.5)) * s, align: j == 0 ? 0 : 1, color: HudPaint.text)
                        }
                        ry += rowH * s
                    }
                    x += cw
                }
                y += (headH + CGFloat(st.rows.count) * rowH) * s
            }
        }
        y += 12 * s
        put(hint, ctx, x: cx, baseline: y + asc(11.5) * s, align: 0.5, color: HudPaint.dim)
    }
}
