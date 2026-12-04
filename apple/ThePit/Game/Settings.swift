// Player-adjustable options, kept in the user defaults.

import Combine
import Foundation

extension GameMode: Codable {}
extension HudSettings.CrosshairStyle: Codable {}

/// Allowed range and step for the numeric settings.
enum SettingRange {
    static let sensitivity = (min: 0.2, max: 8.0, step: 0.05)
    static let fov = (min: 70.0, max: 130.0, step: 1.0)
    static let volume = (min: 0.0, max: 1.0, step: 0.01)
    static let renderScale = (min: 0.5, max: 1.0, step: 0.05)
    static let crosshairSize = (min: 0.5, max: 2.5, step: 0.1)
}

struct SettingsData: Codable, Equatable {
    /// Which game the Play button starts.
    var mode = GameMode.deathmatch
    /// Quake-style: degrees turned = mouse counts x 0.022 x sensitivity. A controller's stick
    /// turns in proportion.
    var sensitivity = 2.2
    var invertY = false
    /// Quake-style field of view: horizontal degrees on a 4:3 screen. Wider screens see more.
    var fov = 100.0
    /// 0...1
    var volume = 0.7
    var showFps = false
    /// Hard bots: they shoot a lot more and hit a lot more. Off is the regular game.
    var hardBots = false
    var crosshairStyle = HudSettings.CrosshairStyle.cross
    /// 0xRRGGBB
    var crosshairColor: UInt32 = 0x7dff8a
    var crosshairSize = 1.0
    /// Fraction of full resolution to draw at (the most, when the resolution is automatic).
    var renderScale = 1.0
    /// Lower the resolution as needed to hold the best frame rate the display can show.
    var autoScale = true

    init() {}

    /// Only what is there and of the right type is taken from a save: anything else keeps its default.
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        func read<T: Decodable>(_ key: CodingKeys, _ fallback: T) -> T { (try? c.decodeIfPresent(T.self, forKey: key)) ?? fallback }
        let d = SettingsData()
        mode = read(.mode, d.mode)
        sensitivity = read(.sensitivity, d.sensitivity)
        invertY = read(.invertY, d.invertY)
        fov = read(.fov, d.fov)
        volume = read(.volume, d.volume)
        showFps = read(.showFps, d.showFps)
        hardBots = read(.hardBots, d.hardBots)
        crosshairStyle = read(.crosshairStyle, d.crosshairStyle)
        crosshairColor = read(.crosshairColor, d.crosshairColor)
        crosshairSize = read(.crosshairSize, d.crosshairSize)
        renderScale = read(.renderScale, d.renderScale)
        autoScale = read(.autoScale, d.autoScale)
        clamp()
    }

    /// ...and only within the ranges the menu offers: a zero field of view from a hand-edited or
    /// outdated save would break the maths downstream.
    mutating func clamp() {
        func fit(_ v: Double, _ r: (min: Double, max: Double, step: Double)) -> Double { v.isFinite ? Swift.min(r.max, Swift.max(r.min, v)) : r.min }
        sensitivity = fit(sensitivity, SettingRange.sensitivity)
        fov = fit(fov, SettingRange.fov)
        volume = fit(volume, SettingRange.volume)
        renderScale = fit(renderScale, SettingRange.renderScale)
        crosshairSize = fit(crosshairSize, SettingRange.crosshairSize)
        crosshairColor &= 0xffffff
    }
}

final class GameSettings: ObservableObject {
    private static let key = "thepit.settings.v1"

    @Published var data: SettingsData {
        didSet {
            if data == oldValue { return }
            save()
            onChange?()
        }
    }
    /// A setting changed: apply it live.
    var onChange: (() -> Void)?

    init() {
        if let saved = UserDefaults.standard.data(forKey: GameSettings.key), let decoded = try? JSONDecoder().decode(SettingsData.self, from: saved) {
            data = decoded
        } else {
            data = SettingsData()
        }
    }

    private func save() {
        if let encoded = try? JSONEncoder().encode(data) { UserDefaults.standard.set(encoded, forKey: GameSettings.key) }
    }

    var hud: HudSettings {
        var h = HudSettings()
        h.crosshairStyle = data.crosshairStyle
        h.crosshairColor = data.crosshairColor
        h.crosshairSize = data.crosshairSize
        h.showFps = data.showFps
        return h
    }
}
