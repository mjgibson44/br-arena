// The eye: where it is, which way it looks, and the matrices that follow from that.

import CoreGraphics
import Foundation
import simd

let DEG = Double.pi / 180

/// A Quake-style field of view (horizontal degrees on a 4:3 screen) as a vertical one, in radians.
/// Wider screens then see more to the sides, not less up and down.
func verticalFov(quake fov: Double) -> Double {
    2 * atan(tan(fov * DEG / 2) * 0.75)
}

struct Camera {
    var eye = Vec3()
    /// Radians, as the simulation measures them: yaw 0 looks down -z and turns left as it grows.
    var yaw = 0.0
    var pitch = 0.0
    /// Vertical field of view, radians.
    var fovY = verticalFov(quake: 100)
    /// Width over height.
    var aspect = 16.0 / 9.0
    // Open terrain: a long view, so the far plane is a long way out.
    let near = 0.1
    let far = 6000.0

    var basis: (forward: Vec3, right: Vec3, up: Vec3) { viewBasis(yaw: yaw, pitch: pitch) }
    var tanHalfY: Double { tan(fovY / 2) }
    var tanHalfX: Double { tan(fovY / 2) * aspect }

    /// World to eye space: x to the right, y up, looking down -z.
    var view: simd_float4x4 {
        let (f, r, u) = basis
        return simd_float4x4(
            SIMD4<Float>(Float(r.x), Float(u.x), Float(-f.x), 0),
            SIMD4<Float>(Float(r.y), Float(u.y), Float(-f.y), 0),
            SIMD4<Float>(Float(r.z), Float(u.z), Float(-f.z), 0),
            SIMD4<Float>(Float(-r.dot(eye)), Float(-u.dot(eye)), Float(f.dot(eye)), 1))
    }

    /// Eye space to clip space, depth running from 0 at the near plane to 1 at the far one.
    var projection: simd_float4x4 {
        let ys = 1 / tanHalfY
        let xs = ys / aspect
        let zs = far / (near - far)
        return simd_float4x4(
            SIMD4<Float>(Float(xs), 0, 0, 0),
            SIMD4<Float>(0, Float(ys), 0, 0),
            SIMD4<Float>(0, 0, Float(zs), -1),
            SIMD4<Float>(0, 0, Float(zs * near), 0))
    }

    /// Where a point in the world is on a screen of the given size (origin top left), or nil if it
    /// is behind the eye.
    func project(_ p: Vec3, width: Double, height: Double) -> CGPoint? {
        let (f, r, u) = basis
        let d = p - eye
        let z = d.dot(f)
        if z <= near { return nil }
        let x = d.dot(r) / (z * tanHalfX)
        let y = d.dot(u) / (z * tanHalfY)
        return CGPoint(x: (x * 0.5 + 0.5) * width, y: (0.5 - y * 0.5) * height)
    }
}
