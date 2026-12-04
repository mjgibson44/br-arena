// The Apple TV app: the whole screen, and a game controller.
//
// While a match is being played the controller belongs to the game alone: nothing it does moves the
// system's focus, and its Menu button pauses rather than leaving for the Home screen. While a menu
// is up it is the other way round: the focus engine moves round the menu, and Menu backs out (of
// the settings, then of the pause menu, and from the first menu out of the game, as it should).

#if os(tvOS)
import GameController
import MetalKit
import SwiftUI
import UIKit

@main
final class AppDelegate: UIResponder, UIApplicationDelegate {
    func application(_ application: UIApplication, didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]? = nil) -> Bool {
        true
    }

    func application(_ application: UIApplication, configurationForConnecting session: UISceneSession, options: UIScene.ConnectionOptions) -> UISceneConfiguration {
        let configuration = UISceneConfiguration(name: "Default", sessionRole: session.role)
        configuration.delegateClass = SceneDelegate.self
        return configuration
    }
}

final class SceneDelegate: UIResponder, UIWindowSceneDelegate {
    var window: UIWindow?
    private var controller: GameViewController?

    func scene(_ scene: UIScene, willConnectTo session: UISceneSession, options: UIScene.ConnectionOptions) {
        guard let scene = scene as? UIWindowScene else { return }
        let window = UIWindow(windowScene: scene)
        let controller = GameViewController()
        window.rootViewController = controller
        window.makeKeyAndVisible()
        self.window = window
        self.controller = controller
    }

    func sceneWillResignActive(_ scene: UIScene) {
        controller?.game?.setForeground(false)
    }

    func sceneDidBecomeActive(_ scene: UIScene) {
        controller?.game?.setForeground(true)
    }
}

final class GameViewController: GCEventViewController {
    private(set) var game: Game?
    private var surface: GameSurface?
    /// When the match was last paused: the press that did it is not also a press on the menu.
    private var pausedAt = 0.0

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .black
        guard let device = MTLCreateSystemDefaultDevice(), let game = try? Game(device: device) else {
            let label = UILabel(frame: view.bounds)
            label.autoresizingMask = [.flexibleWidth, .flexibleHeight]
            label.text = "The Pit could not start on this Apple TV."
            label.textColor = .white
            label.textAlignment = .center
            view.addSubview(label)
            return
        }
        self.game = game

        let metalView = MTKView(frame: view.bounds)
        metalView.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        let surface = GameSurface(game: game) { view in view.window?.screen.nativeScale ?? 1 }
        surface.attach(metalView, framesPerSecond: 60)
        self.surface = surface
        view.addSubview(metalView)

        // The HUD and the menus, drawn over the game.
        let overlay = UIHostingController(rootView: OverlayView(hud: game.hud, menu: game.menu, settings: game.settings))
        overlay.view.backgroundColor = .clear
        overlay.view.frame = view.bounds
        overlay.view.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        addChild(overlay)
        view.addSubview(overlay.view)
        overlay.didMove(toParent: self)

        controllerUserInteractionEnabled = true
        game.onPlayingChanged = { [weak self] playing in
            guard let self else { return }
            self.controllerUserInteractionEnabled = !playing
            if !playing {
                self.pausedAt = CACurrentMediaTime()
                self.setNeedsFocusUpdate()
            }
        }
        game.load()
    }

    override func pressesBegan(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        if let game, presses.contains(where: { $0.type == .menu }) {
            if CACurrentMediaTime() - pausedAt < 0.4 { return }
            if game.menu.back() { return }
        }
        // (From the first menu, Menu leaves the game: the system's to do.)
        super.pressesBegan(presses, with: event)
    }
}
#endif
