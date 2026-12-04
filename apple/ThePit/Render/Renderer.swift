// Draws a frame with Metal.
//
// Built for frame rate. All the ground, out to the horizon, is two draw calls; everything that is
// simply "a light" is one more; and there are a handful of small ones besides (the sky, the
// beacons, the dust, blast shells, the pools of light under each orb). Nothing is allocated while
// drawing: what changes from frame to frame is copied into buffers that are made once.
//
// The shaders are compiled from Shaders.metal when the game starts rather than when it is built,
// so that building it needs nothing beyond Xcode itself.

import CoreGraphics
import Foundation
import Metal
import MetalKit
import simd

/// Never shade more than roughly a 1440p frame, however dense the display is: frame rate matters
/// more than pixel count here.
private let MAX_PIXELS = 2560.0 * 1440.0

private let VEIL_SEGMENTS = 768
private let BEACON_STRENGTH = 1.7
private let BEACON_SIDES = 16
private let SHELL_SEGMENTS = (around: 40, down: 24)
private let DUST_MOTES = 520
let DUST_BOX = 80.0
private let FOG_DENSITY = 1.0 / 1500.0
private let MAX_POOLS = 64

private struct BeaconVertex {
    /// w: 0 at the foot, 1 at the top.
    var position: SIMD4<Float>
    /// xy: which way the surface faces, horizontally.
    var normal: SIMD4<Float>
    var color: SIMD4<Float>
}

enum RenderError: Error, CustomStringConvertible {
    case noShaders
    case noDevice
    case allocation(String)

    var description: String {
        switch self {
        case .noShaders: return "Shaders.metal is missing from the app bundle"
        case .noDevice: return "This machine has no Metal device"
        case .allocation(let what): return "Could not allocate \(what)"
        }
    }
}

/// The air around the camera: where it is in the box of motes, and how they smear.
struct DustState {
    var offset = SIMD3<Float>(0, 0, 0)
    var streak = SIMD3<Float>(0, 0, 0)
    var strength: Float = 0.3
}

/// Everything about a map that the renderer draws from: made once, off the main thread.
final class GroundAssets {
    fileprivate let mesh: GroundMesh
    fileprivate let vertices: MTLBuffer
    fileprivate let core: MTLBuffer
    fileprivate let coreCount: Int
    fileprivate let arc: MTLBuffer
    fileprivate let heightTex: MTLTexture
    fileprivate let lightTex: MTLTexture
    fileprivate let poolTex: MTLTexture
    fileprivate let beacons: MTLBuffer?
    fileprivate let beaconIndices: MTLBuffer?
    fileprivate let beaconIndexCount: Int
    fileprivate let map: MapData
    let triangles: Int

    /// Build the mesh, bake the light and hand it all to the GPU. Slow (a second or so): call it
    /// off the main thread. `progress` is told how far along it is, 0...1.
    init(device: MTLDevice, queue: MTLCommandQueue, map: MapData, progress: ((Double) -> Void)? = nil) throws {
        self.map = map
        let t = map.terrain
        let n = t.cells + 1

        mesh = GroundMesh(cellSize: t.cellSize)
        triangles = (mesh.core.count + mesh.arc.count / 2) / 3
        vertices = try makeBuffer(device, mesh.positions, "ground vertices")
        core = try makeBuffer(device, mesh.core, "ground core")
        coreCount = mesh.core.count
        arc = try makeBuffer(device, mesh.arc, "ground wedges")
        progress?(0.1)

        // Heights, exactly as the simulation has them: the vertex shader reads them one sample at a time.
        let hd = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .r32Float, width: n, height: n, mipmapped: false)
        hd.usage = .shaderRead
        guard let heights = device.makeTexture(descriptor: hd) else { throw RenderError.allocation("height texture") }
        heights.label = "heights"
        heights.replace(region: MTLRegionMake2D(0, 0, n, n), mipmapLevel: 0, withBytes: t.data.values, bytesPerRow: n * MemoryLayout<Float>.stride)
        heightTex = heights

        // Light, baked: the slow part.
        let light = bakeTerrainLight(t, map)
        progress?(0.9)
        let ld = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .rgba8Unorm, width: n, height: n, mipmapped: true)
        ld.usage = .shaderRead
        guard let lightTexture = device.makeTexture(descriptor: ld) else { throw RenderError.allocation("light texture") }
        lightTexture.label = "baked light"
        light.withUnsafeBytes { lightTexture.replace(region: MTLRegionMake2D(0, 0, n, n), mipmapLevel: 0, withBytes: $0.baseAddress!, bytesPerRow: n * 4) }
        if let cb = queue.makeCommandBuffer(), let blit = cb.makeBlitCommandEncoder() {
            blit.generateMipmaps(for: lightTexture)
            blit.endEncoding()
            cb.commit()
            cb.waitUntilCompleted()
        }
        lightTex = lightTexture

        let poolSize = 64
        let pools = bakePoolColors(t, map, size: poolSize)
        let pd = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .rgba8Unorm, width: poolSize, height: poolSize, mipmapped: false)
        pd.usage = .shaderRead
        guard let poolTexture = device.makeTexture(descriptor: pd) else { throw RenderError.allocation("pool texture") }
        poolTexture.label = "beacon colours"
        pools.withUnsafeBytes { poolTexture.replace(region: MTLRegionMake2D(0, 0, poolSize, poolSize), mipmapLevel: 0, withBytes: $0.baseAddress!, bytesPerRow: poolSize * 4) }
        poolTex = poolTexture

        // Landmark pillars of light: purely additive and all in one mesh, so they cost almost nothing.
        var verts: [BeaconVertex] = []
        var indices: [UInt16] = []
        for b in map.beacons {
            let base = t.height(b.x, b.z) - 4
            let first = verts.count
            let color = SIMD4<Float>(Float(b.color.0 * BEACON_STRENGTH), Float(b.color.1 * BEACON_STRENGTH), Float(b.color.2 * BEACON_STRENGTH), 0)
            for row in 0..<2 {
                // (Top row first, as the foot row second.)
                let up = row == 0 ? 1.0 : 0.0
                for k in 0...BEACON_SIDES {
                    let a = Double(k) / Double(BEACON_SIDES) * Double.pi * 2
                    verts.append(
                        BeaconVertex(
                            position: SIMD4<Float>(Float(b.x + sin(a) * b.radius), Float(base + up * b.height), Float(b.z + cos(a) * b.radius), Float(up)),
                            normal: SIMD4<Float>(Float(sin(a)), Float(cos(a)), 0, 0), color: color))
                }
            }
            for k in 0..<BEACON_SIDES {
                let a = first + k
                let c = first + BEACON_SIDES + 1 + k
                indices.append(contentsOf: [UInt16(a), UInt16(c), UInt16(a + 1), UInt16(c), UInt16(c + 1), UInt16(a + 1)])
            }
        }
        if verts.isEmpty {
            beacons = nil
            beaconIndices = nil
        } else {
            beacons = try makeBuffer(device, verts, "beacons")
            beaconIndices = try makeBuffer(device, indices, "beacon indices")
        }
        beaconIndexCount = indices.count
        progress?(1)
    }
}

private func makeBuffer<T>(_ device: MTLDevice, _ values: [T], _ label: String) throws -> MTLBuffer {
    let made = values.withUnsafeBytes { device.makeBuffer(bytes: $0.baseAddress!, length: max($0.count, 4), options: .storageModeShared) }
    guard let buffer = made else { throw RenderError.allocation(label) }
    buffer.label = label
    return buffer
}

/// The buffers one frame's changing data is copied into. There are a few sets, used in turn, so
/// that a frame being drawn by the GPU is never written over by the next.
private final class FrameSlot {
    let uniforms: MTLBuffer
    let additive: MTLBuffer
    let solid: MTLBuffer
    let shells: MTLBuffer
    let pools: MTLBuffer

    init(device: MTLDevice, additiveMax: Int, solidMax: Int) throws {
        func make(_ bytes: Int, _ label: String) throws -> MTLBuffer {
            guard let b = device.makeBuffer(length: bytes, options: .storageModeShared) else { throw RenderError.allocation(label) }
            b.label = label
            return b
        }
        uniforms = try make(FRAME_FLOAT4S * MemoryLayout<SIMD4<Float>>.stride, "frame uniforms")
        additive = try make(additiveMax * MemoryLayout<SpriteInstance>.stride, "glows")
        solid = try make(solidMax * MemoryLayout<SpriteInstance>.stride, "bodies")
        shells = try make(8 * MemoryLayout<ShellInstance>.stride, "shells")
        pools = try make(MAX_POOLS * MemoryLayout<PoolInstance>.stride, "pools")
    }
}

/// How many float4s the shaders' Frame block is (see Shaders.metal).
private let FRAME_FLOAT4S = 48

private enum Blend {
    case opaque
    /// Light added to what is there.
    case additive
    /// Drawn over what is there.
    case alpha
}

final class Renderer {
    static let colorFormat = MTLPixelFormat.bgra8Unorm
    static let depthFormat = MTLPixelFormat.depth32Float
    /// What an empty frame is: the colour of the night behind everything.
    static let clearColor = MTLClearColor(red: 0x15 / 255.0, green: 0x16 / 255.0, blue: 0x1c / 255.0, alpha: 1)

    let device: MTLDevice
    let queue: MTLCommandQueue

    private let groundPipeline: MTLRenderPipelineState
    private let skyPipeline: MTLRenderPipelineState
    private let veilPipeline: MTLRenderPipelineState
    private let beaconPipeline: MTLRenderPipelineState
    private let poolPipeline: MTLRenderPipelineState
    private let dustPipeline: MTLRenderPipelineState
    private let glowPipeline: MTLRenderPipelineState
    private let bodyPipeline: MTLRenderPipelineState
    private let shellPipeline: MTLRenderPipelineState

    /// Written and tested (the ground), tested only (everything that glows), and the sky's, which
    /// sits exactly at the far plane.
    private let depthWrite: MTLDepthStencilState
    private let depthRead: MTLDepthStencilState
    private let depthSky: MTLDepthStencilState

    private let veilVertices: MTLBuffer
    private let veilIndices: MTLBuffer
    private let veilIndexCount: Int
    private let sphereVertices: MTLBuffer
    private let sphereIndices: MTLBuffer
    private let sphereIndexCount: Int
    private let dustSeeds: MTLBuffer

    private var assets: GroundAssets?
    private let slots: [FrameSlot]
    private var slotIndex = 0
    private let inFlight: DispatchSemaphore
    private var uniforms = [SIMD4<Float>](repeating: .zero, count: FRAME_FLOAT4S)

    /// Set to be handed a picture of the next frame drawn (for checking the game by its output).
    /// The view must have `framebufferOnly` off.
    var capture: ((CGImage) -> Void)?

    init(device: MTLDevice) throws {
        self.device = device
        guard let queue = device.makeCommandQueue() else { throw RenderError.allocation("command queue") }
        self.queue = queue

        guard let url = Bundle.main.url(forResource: "Shaders", withExtension: "metal") else { throw RenderError.noShaders }
        let source = try String(contentsOf: url, encoding: .utf8)
        let library = try device.makeLibrary(source: source, options: nil)

        func pipeline(_ name: String, _ blend: Blend) throws -> MTLRenderPipelineState {
            let d = MTLRenderPipelineDescriptor()
            d.label = name
            d.vertexFunction = library.makeFunction(name: "\(name)_vertex")
            d.fragmentFunction = library.makeFunction(name: "\(name)_fragment")
            d.depthAttachmentPixelFormat = Renderer.depthFormat
            let a = d.colorAttachments[0]!
            a.pixelFormat = Renderer.colorFormat
            if blend != .opaque {
                a.isBlendingEnabled = true
                a.rgbBlendOperation = .add
                a.sourceRGBBlendFactor = .sourceAlpha
                a.destinationRGBBlendFactor = blend == .additive ? .one : .oneMinusSourceAlpha
                // (What is on screen stays opaque.)
                a.alphaBlendOperation = .add
                a.sourceAlphaBlendFactor = .zero
                a.destinationAlphaBlendFactor = .one
            }
            return try device.makeRenderPipelineState(descriptor: d)
        }
        groundPipeline = try pipeline("ground", .opaque)
        skyPipeline = try pipeline("sky", .opaque)
        veilPipeline = try pipeline("veil", .additive)
        beaconPipeline = try pipeline("beacon", .additive)
        poolPipeline = try pipeline("pool", .additive)
        dustPipeline = try pipeline("dust", .additive)
        shellPipeline = try pipeline("shell", .additive)
        // One shader for every sprite, blended two ways.
        func sprites(_ label: String, _ blend: Blend) throws -> MTLRenderPipelineState {
            let d = MTLRenderPipelineDescriptor()
            d.label = label
            d.vertexFunction = library.makeFunction(name: "sprite_vertex")
            d.fragmentFunction = library.makeFunction(name: "sprite_fragment")
            d.depthAttachmentPixelFormat = Renderer.depthFormat
            let a = d.colorAttachments[0]!
            a.pixelFormat = Renderer.colorFormat
            a.isBlendingEnabled = true
            a.rgbBlendOperation = .add
            a.sourceRGBBlendFactor = .sourceAlpha
            a.destinationRGBBlendFactor = blend == .additive ? .one : .oneMinusSourceAlpha
            a.alphaBlendOperation = .add
            a.sourceAlphaBlendFactor = .zero
            a.destinationAlphaBlendFactor = .one
            return try device.makeRenderPipelineState(descriptor: d)
        }
        glowPipeline = try sprites("glows", .additive)
        bodyPipeline = try sprites("bodies", .alpha)

        func depth(_ compare: MTLCompareFunction, write: Bool) throws -> MTLDepthStencilState {
            let d = MTLDepthStencilDescriptor()
            d.depthCompareFunction = compare
            d.isDepthWriteEnabled = write
            guard let s = device.makeDepthStencilState(descriptor: d) else { throw RenderError.allocation("depth state") }
            return s
        }
        depthWrite = try depth(.less, write: true)
        depthRead = try depth(.less, write: false)
        depthSky = try depth(.lessEqual, write: false)

        // The veil of dust over the break (battle royale): one strip round the whole edge, a unit
        // circle whose vertices find the ground for themselves.
        var veil: [SIMD4<Float>] = []
        var veilIndex: [UInt16] = []
        for i in 0...VEIL_SEGMENTS {
            let a = Double(i) / Double(VEIL_SEGMENTS) * Double.pi * 2
            for row in 0..<2 {
                veil.append(SIMD4<Float>(Float(cos(a)), Float(row), Float(sin(a)), Float(a)))
            }
            if i < VEIL_SEGMENTS {
                let k = UInt16(i * 2)
                veilIndex.append(contentsOf: [k, k + 1, k + 2, k + 2, k + 1, k + 3])
            }
        }
        veilVertices = try makeBuffer(device, veil, "veil")
        veilIndices = try makeBuffer(device, veilIndex, "veil indices")
        veilIndexCount = veilIndex.count

        // A unit sphere, for blast shells.
        var sphere: [Float] = []
        var sphereIndex: [UInt16] = []
        let (around, down) = SHELL_SEGMENTS
        for j in 0...down {
            let v = Double(j) / Double(down) * Double.pi
            for i in 0...around {
                let u = Double(i) / Double(around) * Double.pi * 2
                sphere.append(Float(-cos(u) * sin(v)))
                sphere.append(Float(cos(v)))
                sphere.append(Float(sin(u) * sin(v)))
            }
        }
        for j in 0..<down {
            for i in 0..<around {
                let a = UInt16(j * (around + 1) + i)
                let b = UInt16((j + 1) * (around + 1) + i)
                if j != 0 { sphereIndex.append(contentsOf: [a, b, a + 1]) }
                if j != down - 1 { sphereIndex.append(contentsOf: [b, b + 1, a + 1]) }
            }
        }
        sphereVertices = try makeBuffer(device, sphere, "sphere")
        sphereIndices = try makeBuffer(device, sphereIndex, "sphere indices")
        sphereIndexCount = sphereIndex.count

        // Dust: a fixed scatter of motes, each a line from its head to its tail.
        var seeds: [SIMD4<Float>] = []
        for _ in 0..<DUST_MOTES {
            let s = SIMD3<Float>(Float.random(in: 0..<1), Float.random(in: 0..<1), Float.random(in: 0..<1))
            seeds.append(SIMD4<Float>(s, 0))
            seeds.append(SIMD4<Float>(s, 1))
        }
        dustSeeds = try makeBuffer(device, seeds, "dust")

        let frames = 3
        var made: [FrameSlot] = []
        for _ in 0..<frames { made.append(try FrameSlot(device: device, additiveMax: ADDITIVE_MAX, solidMax: SOLID_MAX)) }
        slots = made
        inFlight = DispatchSemaphore(value: frames)
    }

    /// Start drawing this ground. (Call on the main thread.)
    func install(_ assets: GroundAssets) {
        self.assets = assets
    }

    var ready: Bool { assets != nil }

    /// The size, in pixels, to draw at for a view of `points` on a screen of `scale` pixels to the
    /// point, at `renderScale` of full resolution.
    static func drawableSize(points: CGSize, scale: CGFloat, renderScale: Double) -> CGSize {
        let w = max(1, Double(points.width))
        let h = max(1, Double(points.height))
        var ratio = min(Double(scale), 2)
        let budget = MAX_PIXELS / (w * h * ratio * ratio)
        if budget < 1 { ratio *= budget.squareRoot() }
        ratio *= renderScale
        return CGSize(width: max(1, (w * ratio).rounded()), height: max(1, (h * ratio).rounded()))
    }

    /// Draw one frame into the view. `time` is seconds of play (it only moves the veil);
    /// `collapseRadius` is how far out the ground ends, or NO_COLLAPSE.
    func draw(in view: MTKView, camera: Camera, time: Double, collapseRadius: Double, dust: DustState, effects: Effects, pools: [PoolInstance]) {
        guard let pass = view.currentRenderPassDescriptor, let drawable = view.currentDrawable else { return }
        inFlight.wait()
        guard let cb = queue.makeCommandBuffer() else {
            inFlight.signal()
            return
        }
        let semaphore = inFlight
        cb.addCompletedHandler { _ in semaphore.signal() }
        guard let enc = cb.makeRenderCommandEncoder(descriptor: pass) else {
            cb.commit()
            return
        }
        if let assets {
            let slot = slots[slotIndex]
            slotIndex = (slotIndex + 1) % slots.count
            encode(enc, slot, assets, camera, time, collapseRadius, dust, effects, pools, drawable.texture.width, drawable.texture.height)
        }
        enc.endEncoding()

        if let capture {
            self.capture = nil
            grab(drawable.texture, cb, capture)
        }
        cb.present(drawable)
        cb.commit()
    }

    private func encode(
        _ enc: MTLRenderCommandEncoder, _ slot: FrameSlot, _ assets: GroundAssets, _ camera: Camera, _ time: Double, _ collapseRadius: Double, _ dust: DustState,
        _ effects: Effects, _ pools: [PoolInstance], _ width: Int, _ height: Int
    ) {
        let map = assets.map
        let t = map.terrain
        let n = Double(t.cells + 1)
        let (fwd, right, up) = camera.basis
        let view = camera.view
        let proj = camera.projection
        let viewProj = proj * view
        let eye = camera.eye
        // The ground mesh is centred on the eye, in whole steps so its vertices never slide over the heights.
        let snap = assets.mesh.snap
        let clipX = roundHalfUp(eye.x / snap) * snap
        let clipZ = roundHalfUp(eye.z / snap) * snap
        let azLength = max(hyp(map.sunDir.x, map.sunDir.z), 1e-9)

        func v4(_ v: Vec3, _ w: Double) -> SIMD4<Float> { SIMD4<Float>(Float(v.x), Float(v.y), Float(v.z), Float(w)) }
        func c4(_ c: (Double, Double, Double), _ w: Double) -> SIMD4<Float> { SIMD4<Float>(Float(c.0), Float(c.1), Float(c.2), Float(w)) }

        uniforms[0] = viewProj.columns.0
        uniforms[1] = viewProj.columns.1
        uniforms[2] = viewProj.columns.2
        uniforms[3] = viewProj.columns.3
        uniforms[4] = view.columns.0
        uniforms[5] = view.columns.1
        uniforms[6] = view.columns.2
        uniforms[7] = view.columns.3
        uniforms[8] = proj.columns.0
        uniforms[9] = proj.columns.1
        uniforms[10] = proj.columns.2
        uniforms[11] = proj.columns.3
        uniforms[12] = v4(eye, time)
        uniforms[13] = v4(right, camera.tanHalfX)
        uniforms[14] = v4(up, camera.tanHalfY)
        uniforms[15] = v4(fwd, FOG_DENSITY)
        uniforms[16] = v4(map.sunDir, t.origin)
        uniforms[17] = c4(map.sunColor, 1 / t.cellSize)
        uniforms[18] = c4(map.skyColor, n)
        // Texel centres sit exactly on the height samples.
        uniforms[19] = c4(map.ambientColor, 1 / (n * t.cellSize))
        uniforms[20] = SIMD4<Float>(Dusk.horizonWarm, Float((0.5 - t.origin / t.cellSize) / n))
        uniforms[21] = SIMD4<Float>(Dusk.horizonCool, Float(effects.lightCount))
        uniforms[22] = SIMD4<Float>(Dusk.mid, Float(effects.ringCount))
        uniforms[23] = SIMD4<Float>(Dusk.zenith, Float(DUST_BOX))
        uniforms[24] = SIMD4<Float>(Float(collapseRadius), Float(1 / t.collapseWidth), Float(t.collapseDepth), 0)
        uniforms[25] = SIMD4<Float>(Float(clipX), Float(clipZ), Float(map.sunDir.x / azLength), Float(map.sunDir.z / azLength))
        uniforms[26] = SIMD4<Float>(dust.offset, dust.strength)
        uniforms[27] = SIMD4<Float>(dust.streak, 0)
        for i in 0..<TERRAIN_DLIGHTS {
            uniforms[28 + i] = effects.lightPos[i]
            uniforms[34 + i] = effects.lightColor[i]
        }
        for i in 0..<TERRAIN_RINGS {
            uniforms[40 + i] = effects.ringPos[i]
            uniforms[43 + i] = effects.ringCol[i]
        }
        uniforms[46] = SIMD4<Float>(Float(width), Float(height), 0, 0)
        uniforms.withUnsafeBytes { slot.uniforms.contents().copyMemory(from: $0.baseAddress!, byteCount: $0.count) }

        enc.setCullMode(.none)
        enc.setVertexBuffer(slot.uniforms, offset: 0, index: 1)
        enc.setFragmentBuffer(slot.uniforms, offset: 0, index: 1)
        enc.setVertexTexture(assets.heightTex, index: 0)
        enc.setFragmentTexture(assets.lightTex, index: 1)
        enc.setFragmentTexture(assets.poolTex, index: 2)

        // The ground: what is always drawn, then only the part of the rest the view can take in.
        enc.setRenderPipelineState(groundPipeline)
        enc.setDepthStencilState(depthWrite)
        enc.setVertexBuffer(assets.vertices, offset: 0, index: 0)
        enc.drawIndexedPrimitives(type: .triangle, indexCount: assets.coreCount, indexType: .uint32, indexBuffer: assets.core, indexBufferOffset: 0)
        let wedges = assets.mesh.aim(yaw: camera.yaw, pitch: camera.pitch, verticalFov: camera.fovY, aspect: camera.aspect)
        if wedges.count > 0 {
            enc.drawIndexedPrimitives(
                type: .triangle, indexCount: wedges.count, indexType: .uint32, indexBuffer: assets.arc, indexBufferOffset: wedges.start * MemoryLayout<UInt32>.stride)
        }

        // The sky, wherever the ground left a gap.
        enc.setRenderPipelineState(skyPipeline)
        enc.setDepthStencilState(depthSky)
        enc.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: 3)

        enc.setDepthStencilState(depthRead)
        // Battle royale: lit dust standing over the edge of what is left.
        if collapseRadius < NO_COLLAPSE && collapseRadius > 0 {
            enc.setRenderPipelineState(veilPipeline)
            enc.setVertexBuffer(veilVertices, offset: 0, index: 0)
            enc.drawIndexedPrimitives(type: .triangle, indexCount: veilIndexCount, indexType: .uint16, indexBuffer: veilIndices, indexBufferOffset: 0)
        }

        if let beacons = assets.beacons, let indices = assets.beaconIndices {
            enc.setRenderPipelineState(beaconPipeline)
            enc.setVertexBuffer(beacons, offset: 0, index: 0)
            enc.drawIndexedPrimitives(type: .triangle, indexCount: assets.beaconIndexCount, indexType: .uint16, indexBuffer: indices, indexBufferOffset: 0)
        }

        // Pools of light on the sand under each orb, drawn a hair above it.
        let poolCount = min(pools.count, MAX_POOLS)
        if poolCount > 0 {
            pools.withUnsafeBytes { slot.pools.contents().copyMemory(from: $0.baseAddress!, byteCount: poolCount * MemoryLayout<PoolInstance>.stride) }
            enc.setRenderPipelineState(poolPipeline)
            enc.setDepthBias(-4, slopeScale: -2, clamp: 0)
            enc.setVertexBuffer(slot.pools, offset: 0, index: 2)
            enc.drawPrimitives(type: .triangleStrip, vertexStart: 0, vertexCount: 4, instanceCount: poolCount)
            enc.setDepthBias(0, slopeScale: 0, clamp: 0)
        }

        enc.setRenderPipelineState(dustPipeline)
        enc.setVertexBuffer(dustSeeds, offset: 0, index: 0)
        enc.drawPrimitives(type: .line, vertexStart: 0, vertexCount: DUST_MOTES * 2)

        // Bodies, solid, so that each keeps its colour whatever is behind it.
        let bodies = effects.solid.instances
        if !bodies.isEmpty {
            bodies.withUnsafeBytes { slot.solid.contents().copyMemory(from: $0.baseAddress!, byteCount: $0.count) }
            enc.setRenderPipelineState(bodyPipeline)
            enc.setVertexBuffer(slot.solid, offset: 0, index: 2)
            enc.drawPrimitives(type: .triangleStrip, vertexStart: 0, vertexCount: 4, instanceCount: bodies.count)
        }

        let shells = effects.shellInstances
        if !shells.isEmpty {
            shells.withUnsafeBytes { slot.shells.contents().copyMemory(from: $0.baseAddress!, byteCount: $0.count) }
            enc.setRenderPipelineState(shellPipeline)
            enc.setVertexBuffer(sphereVertices, offset: 0, index: 0)
            enc.setVertexBuffer(slot.shells, offset: 0, index: 2)
            enc.drawIndexedPrimitives(
                type: .triangle, indexCount: sphereIndexCount, indexType: .uint16, indexBuffer: sphereIndices, indexBufferOffset: 0, instanceCount: shells.count)
        }

        // And everything that is simply a light, in one call.
        let glows = effects.additive.instances
        if !glows.isEmpty {
            glows.withUnsafeBytes { slot.additive.contents().copyMemory(from: $0.baseAddress!, byteCount: $0.count) }
            enc.setRenderPipelineState(glowPipeline)
            enc.setVertexBuffer(slot.additive, offset: 0, index: 2)
            enc.drawPrimitives(type: .triangleStrip, vertexStart: 0, vertexCount: 4, instanceCount: glows.count)
        }
    }

    /// Copy what was drawn somewhere it can be read back from, and hand it over as a picture once
    /// the GPU has finished.
    private func grab(_ texture: MTLTexture, _ cb: MTLCommandBuffer, _ done: @escaping (CGImage) -> Void) {
        let w = texture.width
        let h = texture.height
        let d = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: texture.pixelFormat, width: w, height: h, mipmapped: false)
        d.usage = .shaderRead
        #if os(macOS)
        d.storageMode = device.hasUnifiedMemory ? .shared : .managed
        #else
        d.storageMode = .shared
        #endif
        guard let copy = device.makeTexture(descriptor: d), let blit = cb.makeBlitCommandEncoder() else { return }
        blit.copy(
            from: texture, sourceSlice: 0, sourceLevel: 0, sourceOrigin: MTLOrigin(x: 0, y: 0, z: 0), sourceSize: MTLSize(width: w, height: h, depth: 1), to: copy,
            destinationSlice: 0, destinationLevel: 0, destinationOrigin: MTLOrigin(x: 0, y: 0, z: 0))
        #if os(macOS)
        if copy.storageMode == .managed { blit.synchronize(resource: copy) }
        #endif
        blit.endEncoding()
        cb.addCompletedHandler { _ in
            var bytes = [UInt8](repeating: 0, count: w * h * 4)
            copy.getBytes(&bytes, bytesPerRow: w * 4, from: MTLRegionMake2D(0, 0, w, h), mipmapLevel: 0)
            let info = CGBitmapInfo.byteOrder32Little.rawValue | CGImageAlphaInfo.noneSkipFirst.rawValue
            guard let space = CGColorSpace(name: CGColorSpace.sRGB), let provider = CGDataProvider(data: Data(bytes) as CFData),
                let image = CGImage(
                    width: w, height: h, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: w * 4, space: space, bitmapInfo: CGBitmapInfo(rawValue: info),
                    provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
            else { return }
            DispatchQueue.main.async { done(image) }
        }
    }
}
