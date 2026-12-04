// The menus: what to play, the pause menu over a match in progress, and the settings.
//
// Every length is written as it would be on a Mac and multiplied by Platform.uiScale on its way to
// the screen, so that the same layout reads from a sofa. On Apple TV everything here is reached
// with the focus engine (a controller's stick or pad, or the Siri Remote); on a Mac, with the mouse.

import Combine
import SwiftUI

/// What differs between the machines this runs on.
enum Platform {
    #if os(tvOS)
    static let hasKeyboard = false
    /// The system moves round the menu from the controller itself.
    static let menuTakesController = true
    static let uiScale: CGFloat = 1.6
    static let hudScale: CGFloat = 1.5
    #else
    static let hasKeyboard = true
    static let menuTakesController = false
    static let uiScale: CGFloat = 1
    static let hudScale: CGFloat = 1
    #endif
}

// MARK: - What the menu knows

final class MenuModel: ObservableObject {
    enum Tab {
        /// The match under way (only while there is one).
        case match
        case play
        case settings
    }

    @Published var visible = false
    /// How far along building the arena is (0...1), or nil once it is built.
    @Published var loading: Double?
    /// A match is under way behind the menu...
    @Published var paused = false
    /// ...in this mode...
    @Published var sessionMode = GameMode.deathmatch
    /// ...and it is decided, or over for you.
    @Published var sessionOver = false
    @Published var tab = Tab.play
    @Published var note = ""
    /// How the match ended for you, in a headline and a line under it.
    @Published var resultTitle = ""
    @Published var resultSub = ""
    @Published var padConnected = false
    private(set) var stats: MatchStats?

    /// Play in the chosen mode, or carry on with the match behind the menu.
    var onPlay: () -> Void = {}
    /// Start again from scratch in the chosen mode, and play.
    var onNewMatch: () -> Void = {}
    /// Give up the match in progress, and go back to choosing one.
    var onLeave: () -> Void = {}

    func show(paused: Bool, mode: GameMode = .deathmatch, over: Bool = false) {
        self.paused = paused
        sessionMode = mode
        sessionOver = over
        tab = paused ? .match : .play
        visible = true
    }

    func hide() {
        visible = false
    }

    func setResult(_ result: (title: String, sub: String)?, _ stats: MatchStats?) {
        self.stats = stats
        resultTitle = result?.title ?? ""
        resultSub = result?.sub ?? ""
    }

    /// The main button of whatever is showing (Return, or a controller's A on a Mac).
    func primary() {
        if !visible || loading != nil { return }
        if tab == .match && sessionOver {
            onNewMatch()
        } else if tab != .settings {
            onPlay()
        }
    }

    /// Esc, or a controller's B: out of the settings, or back into the match. Returns false if
    /// there was nowhere to go back to.
    @discardableResult func back() -> Bool {
        if !visible { return false }
        if tab == .settings {
            tab = paused ? .match : .play
            return true
        }
        if paused && !sessionOver {
            onPlay()
            return true
        }
        return false
    }
}

// MARK: - Look

private let U = Platform.uiScale

private enum Paint {
    static func rgba(_ r: Double, _ g: Double, _ b: Double, _ a: Double = 1) -> Color {
        Color(.sRGB, red: r / 255, green: g / 255, blue: b / 255, opacity: a)
    }

    static func hex(_ h: UInt32, _ a: Double = 1) -> Color {
        rgba(Double((h >> 16) & 255), Double((h >> 8) & 255), Double(h & 255), a)
    }

    static let text = hex(0xeef1f6)
    static let dim = hex(0x9aa3b2)
    static let accent = hex(0xff7a2a)
    static let onAccent = hex(0x15100a)
    static let gold = hex(0xffd76a)
    static let card = rgba(17, 19, 26, 0.94)
    static let edge = rgba(255, 255, 255, 0.09)
    static let plate = rgba(255, 255, 255, 0.06)
    static let plateLit = rgba(255, 255, 255, 0.14)
    static let veil = Gradient(colors: [rgba(8, 9, 13, 0.55), rgba(8, 9, 13, 0.86)])
}

private func ui(_ size: CGFloat, _ weight: Font.Weight = .regular) -> Font {
    .system(size: size * U, weight: weight)
}

/// A button that looks the same everywhere: no platter of the system's own, so that what shows
/// focus (on Apple TV) and the pointer (on a Mac) is ours to draw.
private struct BareStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.opacity(configuration.isPressed ? 0.7 : 1)
    }
}

/// The face of a button: lit when the pointer is over it or the focus is on it.
private struct Face<Content: View>: View {
    var filled = false
    var selected = false
    var padH: CGFloat = 18
    var padV: CGFloat = 11
    @ViewBuilder var content: () -> Content
    @Environment(\.isFocused) private var focused
    @Environment(\.isEnabled) private var enabled
    @State private var hovered = false

    var body: some View {
        let lit = (focused || hovered) && enabled
        content()
            .foregroundStyle(filled ? Paint.onAccent : (selected || lit ? Paint.text : Paint.dim))
            .padding(.horizontal, padH * U)
            .padding(.vertical, padV * U)
            .frame(maxWidth: .infinity)
            .background(
                RoundedRectangle(cornerRadius: 6 * U)
                    .fill(filled ? Paint.accent : selected ? Paint.accent.opacity(0.22) : lit ? Paint.plateLit : Paint.plate)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 6 * U)
                    .strokeBorder(focused ? Paint.text : selected ? Paint.accent : Paint.edge, lineWidth: (focused ? 2 : 1) * U)
            )
            .brightness(filled && lit ? 0.12 : 0)
            .scaleEffect(focused ? 1.04 : 1)
            .opacity(enabled ? 1 : 0.5)
            .animation(.easeOut(duration: 0.1), value: focused)
            .contentShape(Rectangle())
            #if os(macOS)
            .onHover { hovered = $0 }
            #endif
    }
}

private struct FieldLabel: View {
    let text: String

    init(_ text: String) {
        self.text = text
    }

    var body: some View {
        Text(text.uppercased())
            .font(ui(11, .semibold))
            .tracking(1.8 * U)
            .foregroundStyle(Paint.dim)
    }
}

/// One of a few, side by side.
private struct Choice<T: Hashable>: View {
    let options: [(value: T, name: String)]
    @Binding var value: T

    var body: some View {
        HStack(spacing: 6 * U) {
            ForEach(Array(options.enumerated()), id: \.offset) { _, option in
                Button {
                    value = option.value
                } label: {
                    Face(selected: value == option.value, padH: 12, padV: 9) {
                        Text(option.name).font(ui(13, .semibold)).lineLimit(1)
                    }
                }
                .buttonStyle(BareStyle())
            }
        }
    }
}

private struct Row<Control: View>: View {
    let label: String
    @ViewBuilder var control: () -> Control

    var body: some View {
        HStack(spacing: 12 * U) {
            Text(label).font(ui(13)).foregroundStyle(Paint.text).frame(width: 150 * U, alignment: .leading)
            control()
        }
        .frame(minHeight: 30 * U)
    }
}

/// A number in a range: a slider where there is a pointer, and a pair of buttons where there is not.
private struct NumberRow: View {
    let label: String
    @Binding var value: Double
    let range: (min: Double, max: Double, step: Double)
    let format: (Double) -> String

    private func nudge(_ by: Double) {
        let stepped = ((value + by * range.step) / range.step).rounded() * range.step
        value = min(range.max, max(range.min, stepped))
    }

    var body: some View {
        Row(label: label) {
            #if os(tvOS)
            let coarse = max(1, ((range.max - range.min) / range.step / 20).rounded())
            Button {
                nudge(-coarse)
            } label: {
                Face(padH: 14, padV: 7) { Text("−").font(ui(15, .bold)) }
            }
            .buttonStyle(BareStyle())
            .frame(width: 54 * U)
            Text(format(value)).font(ui(13, .semibold).monospacedDigit()).foregroundStyle(Paint.text).frame(width: 70 * U)
            Button {
                nudge(coarse)
            } label: {
                Face(padH: 14, padV: 7) { Text("+").font(ui(15, .bold)) }
            }
            .buttonStyle(BareStyle())
            .frame(width: 54 * U)
            Spacer(minLength: 0)
            #else
            Slider(value: $value, in: range.min...range.max, step: range.step)
                .tint(Paint.accent)
                .controlSize(.small)
            Text(format(value)).font(ui(12, .medium).monospacedDigit()).foregroundStyle(Paint.dim).frame(width: 44 * U, alignment: .trailing)
            #endif
        }
    }
}

private struct SwitchRow: View {
    let label: String
    @Binding var value: Bool

    var body: some View {
        Row(label: label) {
            Choice(options: [(false, "Off"), (true, "On")], value: $value).frame(width: 150 * U)
            Spacer(minLength: 0)
        }
    }
}

private let CROSSHAIR_COLOURS: [UInt32] = [0x7dff8a, 0xffffff, 0x3fe8ff, 0xffd34d, 0xff7a2a, 0xff3df2, 0xff5647]

private struct SwatchRow: View {
    let label: String
    @Binding var value: UInt32

    var body: some View {
        Row(label: label) {
            ForEach(CROSSHAIR_COLOURS, id: \.self) { hex in
                Button {
                    value = hex
                } label: {
                    Swatch(hex: hex, selected: value == hex)
                }
                .buttonStyle(BareStyle())
            }
            Spacer(minLength: 0)
        }
    }

    private struct Swatch: View {
        let hex: UInt32
        let selected: Bool
        @Environment(\.isFocused) private var focused

        var body: some View {
            Circle()
                .fill(Paint.hex(hex))
                .frame(width: 20 * U, height: 20 * U)
                .overlay(Circle().strokeBorder(focused || selected ? Paint.text : Paint.edge, lineWidth: (focused ? 3 : selected ? 2 : 1) * U))
                .scaleEffect(focused ? 1.25 : 1)
                .padding(3 * U)
        }
    }
}

// MARK: - The menu

private let SUBTITLE = "Dune Sea · ski, boost and shoot across a vast pit of sand"

private let KEYBOARD_CONTROLS: [(String, String)] = [
    ("W A S D", "Steer"),
    ("Mouse", "Look"),
    ("Space", "Boost — burns energy to climb and fly"),
    ("Shift", "Burst — a shove the way you are steering; 15 s to recover"),
    ("Left click", "Blast Orb"),
    ("Right click", "Pulse Repeater — hold"),
    ("K", "Respawn (deathmatch)"),
    ("Enter", "New match, once a match is over"),
    ("Esc", "Menu"),
]

private let PAD_CONTROLS: [(String, String)] = [
    ("Left stick", "Steer"),
    ("Right stick", "Look"),
    ("L2 or A", "Boost — burns energy to climb and fly"),
    ("L1 or X", "Burst — a shove the way you are steering; 15 s to recover"),
    ("R2", "Blast Orb"),
    ("R1", "Pulse Repeater — hold"),
    ("Y", "Respawn (deathmatch)"),
    ("A", "New match, once a match is over"),
    ("Menu", "Pause"),
]

struct MenuView: View {
    @ObservedObject var menu: MenuModel
    @ObservedObject var settings: GameSettings

    var body: some View {
        ZStack {
            RadialGradient(gradient: Paint.veil, center: .center, startRadius: 0, endRadius: 900 * U).ignoresSafeArea()
            card
                .frame(width: 880 * U)
                .frame(maxHeight: 640 * U)
                .background(RoundedRectangle(cornerRadius: 10 * U).fill(Paint.card))
                .overlay(RoundedRectangle(cornerRadius: 10 * U).strokeBorder(Paint.edge, lineWidth: 1))
                .shadow(color: .black.opacity(0.6), radius: 40 * U, y: 24 * U)
                .padding(16 * U)
        }
        .preferredColorScheme(.dark)
    }

    private var card: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .bottom, spacing: 24 * U) {
                VStack(alignment: .leading, spacing: 4 * U) {
                    Text("THE PIT").font(ui(34, .heavy)).tracking(3.4 * U).foregroundStyle(Paint.text)
                    Text(SUBTITLE).font(ui(13)).tracking(1 * U).foregroundStyle(Paint.dim)
                }
                Spacer(minLength: 0)
                tabs
            }
            .padding(.horizontal, 28 * U)
            .padding(.top, 22 * U)
            .padding(.bottom, 16 * U)
            Rectangle().fill(Paint.edge).frame(height: 1)

            Group {
                switch menu.tab {
                case .match: matchTab
                case .play: playTab
                case .settings: settingsTab
                }
            }
            .padding(.horizontal, 28 * U)
            .padding(.vertical, 20 * U)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)

            if !menu.note.isEmpty {
                Text(menu.note).font(ui(13)).foregroundStyle(Paint.gold).padding(.horizontal, 28 * U).padding(.bottom, 18 * U)
            }
        }
    }

    private var tabs: some View {
        HStack(spacing: 6 * U) {
            if menu.paused { tab(.match, menu.sessionMode.title) }
            tab(.play, "Single player")
            tab(.settings, "Settings")
        }
        .fixedSize()
    }

    private func tab(_ which: MenuModel.Tab, _ name: String) -> some View {
        Button {
            menu.tab = which
        } label: {
            Face(selected: menu.tab == which, padH: 14, padV: 8) {
                Text(name.uppercased()).font(ui(12, .bold)).tracking(1.2 * U).lineLimit(1)
            }
        }
        .buttonStyle(BareStyle())
    }

    // MARK: Single player

    private var modeBinding: Binding<GameMode> {
        Binding(get: { settings.data.mode }, set: { settings.data.mode = $0 })
    }

    private var playTab: some View {
        VStack(alignment: .leading, spacing: 10 * U) {
            FieldLabel("Mode")
            Choice(options: GameMode.allCases.map { ($0, $0.title) }, value: modeBinding).frame(width: 420 * U)
            Text(
                settings.data.mode == .deathmatch
                    ? "The open arena  ·  six bots  ·  you come back whenever you are shot down  ·  first to \(DEATHMATCH_SCORE) kills"
                    : "Nine bots  ·  everyone starts on the rim  ·  the ground falls away from the outside in  ·  last one standing wins"
            )
            .font(ui(12.5))
            .foregroundStyle(Paint.dim)
            .fixedSize(horizontal: false, vertical: true)

            FieldLabel("Bot difficulty").padding(.top, 12 * U)
            Choice(options: [(false, "Regular"), (true, "Hard")], value: $settings.data.hardBots).frame(width: 280 * U)

            Spacer(minLength: 12 * U)
            if !Platform.hasKeyboard && !menu.padConnected {
                Text("Connect a game controller to play: the Siri Remote has no sticks to steer and look with.")
                    .font(ui(13))
                    .foregroundStyle(Paint.gold)
            }
            HStack {
                Button {
                    menu.onPlay()
                } label: {
                    Face(filled: true, padH: 30, padV: 14) {
                        Text(playTitle.uppercased()).font(ui(17, .bold)).tracking(2 * U).lineLimit(1)
                    }
                }
                .buttonStyle(BareStyle())
                .disabled(menu.loading != nil)
                .frame(width: 300 * U)
                Spacer(minLength: 0)
            }
        }
    }

    private var playTitle: String {
        if let f = menu.loading { return "Building arena… \(Int((f * 100).rounded()))%" }
        return "Play"
    }

    // MARK: The match under way

    private var matchTab: some View {
        VStack(spacing: 0) {
            Text((menu.sessionOver ? "Match over  ·  \(menu.sessionMode.title)" : "Paused  ·  \(menu.sessionMode.title)").uppercased())
                .font(ui(11, .semibold))
                .tracking(2.2 * U)
                .foregroundStyle(Paint.accent)
            Text((menu.resultTitle.isEmpty ? (menu.sessionOver ? "Match over" : "Paused") : menu.resultTitle).uppercased())
                .font(ui(34, .heavy))
                .tracking(3.4 * U)
                .foregroundStyle(menu.sessionOver ? Paint.gold : Paint.text)
                .padding(.top, 6 * U)
            if !menu.resultSub.isEmpty {
                Text(menu.resultSub).font(ui(14)).foregroundStyle(Paint.dim).padding(.top, 4 * U)
            }
            if menu.sessionOver, let stats = menu.stats {
                StatsView(stats: stats).padding(.top, 16 * U)
            }
            VStack(spacing: 8 * U) {
                if menu.sessionOver {
                    stack("New match", filled: true) { menu.onNewMatch() }
                } else {
                    stack("Resume", filled: true) { menu.onPlay() }
                    stack("Restart") { menu.onNewMatch() }
                }
                stack("Settings") { menu.tab = .settings }
                stack("Leave match") { menu.onLeave() }
            }
            .frame(width: 340 * U)
            .padding(.top, 22 * U)
            Spacer(minLength: 0)
        }
        .frame(maxWidth: .infinity)
    }

    private func stack(_ name: String, filled: Bool = false, _ action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Face(filled: filled, padH: 18, padV: 12) {
                Text(name.uppercased()).font(ui(14, .bold)).tracking(1.4 * U)
            }
        }
        .buttonStyle(BareStyle())
    }

    // MARK: Settings

    private var settingsTab: some View {
        HStack(alignment: .top, spacing: 32 * U) {
            VStack(alignment: .leading, spacing: 6 * U) {
                FieldLabel(Platform.hasKeyboard ? "Mouse and sound" : "Look and sound").padding(.bottom, 4 * U)
                NumberRow(label: Platform.hasKeyboard ? "Mouse sensitivity" : "Look sensitivity", value: $settings.data.sensitivity, range: SettingRange.sensitivity) {
                    String(format: "%.2f", $0)
                }
                SwitchRow(label: Platform.hasKeyboard ? "Invert mouse Y" : "Invert look Y", value: $settings.data.invertY)
                NumberRow(label: "Field of view", value: $settings.data.fov, range: SettingRange.fov) { "\(Int($0.rounded()))" }
                NumberRow(label: "Volume", value: $settings.data.volume, range: SettingRange.volume) { "\(Int(($0 * 100).rounded()))%" }
                NumberRow(label: "Crosshair size", value: $settings.data.crosshairSize, range: SettingRange.crosshairSize) { String(format: "%.1f", $0) }
                Row(label: "Crosshair") {
                    Choice(options: [(HudSettings.CrosshairStyle.cross, "Cross"), (.dot, "Dot"), (.circle, "Circle")], value: $settings.data.crosshairStyle)
                }
                SwatchRow(label: "Crosshair colour", value: $settings.data.crosshairColor)

                FieldLabel("Graphics").padding(.top, 12 * U).padding(.bottom, 4 * U)
                NumberRow(label: "Resolution", value: $settings.data.renderScale, range: SettingRange.renderScale) { "\(Int(($0 * 100).rounded()))%" }
                SwitchRow(label: "Auto resolution", value: $settings.data.autoScale)
                SwitchRow(label: "Show FPS", value: $settings.data.showFps)
            }
            .frame(width: 430 * U, alignment: .leading)

            VStack(alignment: .leading, spacing: 6 * U) {
                if Platform.hasKeyboard {
                    FieldLabel("Controls").padding(.bottom, 4 * U)
                    controls(KEYBOARD_CONTROLS)
                    FieldLabel("Controller").padding(.top, 10 * U).padding(.bottom, 4 * U)
                    controls(Array(PAD_CONTROLS.prefix(6)) + [("Y · Menu", "Respawn · pause")])
                } else {
                    FieldLabel("Controller").padding(.bottom, 4 * U)
                    controls(PAD_CONTROLS)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private func controls(_ rows: [(String, String)]) -> some View {
        VStack(alignment: .leading, spacing: 4 * U) {
            ForEach(Array(rows.enumerated()), id: \.offset) { _, row in
                HStack(alignment: .firstTextBaseline, spacing: 10 * U) {
                    Text(row.0).font(ui(11.5, .semibold)).foregroundStyle(Paint.text).frame(width: 84 * U, alignment: .leading)
                    Text(row.1).font(ui(11.5)).foregroundStyle(Paint.dim).fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }
}

/// How a match went: the headline numbers, and a table by weapon.
private struct StatsView: View {
    let stats: MatchStats

    var body: some View {
        VStack(spacing: 12 * U) {
            HStack(spacing: 8 * U) {
                ForEach(Array(stats.tiles.enumerated()), id: \.offset) { _, tile in
                    VStack(spacing: 2 * U) {
                        Text(tile.value).font(ui(18, .bold).monospacedDigit()).foregroundStyle(Paint.text)
                        Text(tile.label.uppercased()).font(ui(9.5, .semibold)).tracking(1.2 * U).foregroundStyle(Paint.dim)
                    }
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, 8 * U)
                    .background(RoundedRectangle(cornerRadius: 6 * U).fill(Paint.plate))
                }
            }
            Grid(horizontalSpacing: 18 * U, verticalSpacing: 4 * U) {
                GridRow {
                    ForEach(Array(stats.columns.enumerated()), id: \.offset) { i, column in
                        Text(column.uppercased())
                            .font(ui(9.5, .semibold))
                            .tracking(1.2 * U)
                            .foregroundStyle(Paint.dim)
                            .gridColumnAlignment(i == 0 ? .leading : .trailing)
                    }
                }
                ForEach(Array(stats.rows.enumerated()), id: \.offset) { _, row in
                    GridRow {
                        ForEach(Array(row.enumerated()), id: \.offset) { i, cell in
                            Text(cell).font(ui(12.5, i == 0 ? .semibold : .regular).monospacedDigit()).foregroundStyle(i == 0 ? Paint.text : Paint.dim)
                        }
                    }
                }
            }
        }
        .frame(width: 520 * U)
    }
}

// MARK: - Everything drawn over the game

struct OverlayView: View {
    let hud: HudModel
    @ObservedObject var menu: MenuModel
    let settings: GameSettings

    var body: some View {
        ZStack {
            HudView(model: hud, scale: Platform.hudScale)
            if menu.visible {
                MenuView(menu: menu, settings: settings)
            }
        }
    }
}
