// The Metal view the game is drawn into: the same on a Mac and on Apple TV.

import MetalKit

/// Calls the game once for every frame the display shows.
final class GameSurface: NSObject, MTKViewDelegate {
    private let game: Game
    /// How many pixels the screen the view is on has to the point.
    private let scale: (MTKView) -> CGFloat
    /// Called after each frame (for automated checks).
    var afterFrame: (() -> Void)?

    init(game: Game, scale: @escaping (MTKView) -> CGFloat) {
        self.game = game
        self.scale = scale
    }

    /// Set a view up to be drawn into by the game's renderer.
    func attach(_ view: MTKView, framesPerSecond: Int) {
        view.device = game.renderer.device
        view.colorPixelFormat = Renderer.colorFormat
        view.depthStencilPixelFormat = Renderer.depthFormat
        view.clearColor = Renderer.clearColor
        view.clearDepth = 1
        view.sampleCount = 1
        // The game chooses its own resolution (see Renderer.drawableSize).
        view.autoResizeDrawable = false
        view.preferredFramesPerSecond = framesPerSecond
        view.isPaused = false
        view.enableSetNeedsDisplay = false
        #if os(macOS)
        // Colours are written as they should look on a standard display; say so, or a wide-gamut
        // one shows them more saturated than they were chosen.
        view.colorspace = CGColorSpace(name: CGColorSpace.sRGB)
        #endif
        view.delegate = self
    }

    func mtkView(_ view: MTKView, drawableSizeWillChange size: CGSize) {}

    func draw(in view: MTKView) {
        game.frame(in: view, scale: scale(view))
        afterFrame?()
    }
}
