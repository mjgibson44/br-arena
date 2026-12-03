// The Arena's blocks, drawn: every wall, pillar, platform and ramp of a map
// as one mesh, lit the way the ground is (the same low sun, sky and haze, and
// the same shots and orbs lighting them as they pass), in a few flat colours
// with a dark line round the edge of every face and a faint grid across it,
// so that each shape reads at a glance and so does how far away it is.
//
// In a battle royale each block sinks with the ground under its middle: the
// vertex shader works that out from the same numbers the ground uses, so
// nothing has to be sent to the GPU as the edge closes in.

import * as THREE from 'three';
import type { RGB } from '../sim/mapdef';
import type { BlockDef } from '../sim/solids';
import { TERRAIN_DLIGHTS, TERRAIN_RINGS, type TerrainUniforms } from './terrainMesh';

const VERT = /* glsl */ `
uniform vec4 collapse;
uniform vec3 camPos;
uniform vec2 sunAz;
uniform vec3 fogWarm;
uniform vec3 fogCool;
uniform float fogDensity;
attribute vec3 tone;
attribute vec2 centre;
attribute vec4 face;
varying vec3 vWorld;
varying vec3 vNormal;
varying vec3 vTone;
varying vec4 vFace;
varying vec4 vHaze;
varying float vDist;
void main() {
  // As far down as the ground under its middle has gone (see Heightfield.sunk).
  float k = clamp((length(centre) - collapse.x) * collapse.y, 0.0, 1.0);
  vec3 wp = position;
  wp.y -= collapse.z * k * k * (3.0 - 2.0 * k);
  vWorld = wp;
  vNormal = normal;
  vTone = tone;
  vFace = face;
  vec3 toVert = wp - camPos;
  float dist = length(toVert);
  float s = dot(toVert.xz, sunAz) / max(length(toVert.xz), 1e-4) * 0.5 + 0.5;
  vHaze = vec4(mix(fogCool, fogWarm, s * s), 1.0 - exp(-pow(dist * fogDensity, 1.5)));
  vDist = dist;
  gl_Position = projectionMatrix * viewMatrix * vec4(wp, 1.0);
}
`;

const FRAG = /* glsl */ `
uniform vec3 sunDir;
uniform vec3 sunColor;
uniform vec3 skyColor;
uniform vec3 ambientColor;
uniform vec4 dlPos[${TERRAIN_DLIGHTS}];
uniform vec3 dlColor[${TERRAIN_DLIGHTS}];
uniform int lightCount;
uniform vec4 ringPos[${TERRAIN_RINGS}];
uniform vec4 ringCol[${TERRAIN_RINGS}];
uniform int ringCount;
varying vec3 vWorld;
varying vec3 vNormal;
varying vec3 vTone;
varying vec4 vFace;
varying vec4 vHaze;
varying float vDist;
void main() {
  vec3 n = normalize(vNormal);
  // (A little more light from the sky than the sand gets: walls turned from the sun would otherwise be nearly black.)
  vec3 light = sunColor * max(dot(n, sunDir), 0.0) + skyColor * (0.8 + 0.4 * n.y) + ambientColor * 1.8;
  vec3 c = vTone * light;
  // Walls darken a little towards their feet.
  if (abs(n.y) < 0.5) c *= mix(0.72, 1.0, smoothstep(0.0, 2.5, vFace.y));
  // A faint grid every four metres, and a dark line round the edge of the face.
  float w = 0.04 + vDist * 0.0012;
  vec2 g = abs(fract(vFace.xy / 4.0 + 0.5) - 0.5) * 4.0;
  if (vDist < 220.0) c *= 1.0 - 0.1 * (1.0 - smoothstep(w, w * 2.0, min(g.x, g.y))) * (1.0 - vDist / 220.0);
  float e = min(min(vFace.x, vFace.z - vFace.x), min(vFace.y, vFace.w - vFace.y));
  float ew = 0.07 + vDist * 0.0018;
  c *= mix(0.45, 1.0, smoothstep(ew, ew * 2.0, e));

  vec3 l = vec3(0.0);
  for (int i = 0; i < ${TERRAIN_DLIGHTS}; i++) {
    if (i >= lightCount) break;
    vec3 d = dlPos[i].xyz - vWorld;
    float dl = length(d);
    float a = max(0.0, 1.0 - dl / dlPos[i].w);
    float ndl = max(dot(n, d / max(dl, 0.001)), 0.0) * 0.7 + 0.3;
    l += dlColor[i] * (a * a * ndl);
  }
  for (int i = 0; i < ${TERRAIN_RINGS}; i++) {
    if (i >= ringCount) break;
    float dr = (distance(vWorld, ringPos[i].xyz) - ringPos[i].w) / ringCol[i].w;
    l += ringCol[i].rgb * exp(-dr * dr);
  }
  c += l * 0.85;
  float m = max(c.r, max(c.g, c.b));
  if (m > 1.0) c = mix(c / m, vec3(1.0), min((m - 1.0) * 0.4, 0.7));
  gl_FragColor = vec4(mix(c, vHaze.rgb, vHaze.a), 1.0);
}
`;

type V3 = [number, number, number];

/** Every block's faces, gathered into one set of buffers. */
export class BlockFaces {
  readonly position: number[] = [];
  readonly normal: number[] = [];
  readonly tone: number[] = [];
  readonly centre: number[] = [];
  readonly face: number[] = [];
  readonly index: number[] = [];
  private rgb: RGB = [1, 1, 1];
  private cx = 0;
  private cz = 0;
  /** A point inside the block being added: each of its faces is turned to face away from it. */
  private inside: V3 = [0, 0, 0];

  /** Add a block, in this colour. */
  block(d: BlockDef, rgb: RGB): void {
    this.rgb = rgb;
    this.cx = d.anchor ? d.anchor[0] : (d.min[0] + d.max[0]) / 2;
    this.cz = d.anchor ? d.anchor[1] : (d.min[2] + d.max[2]) / 2;
    if (d.ramp) this.ramp(d);
    else this.box(d);
  }

  /**
   * A flat face with corners `p` (three or four, in order round it), each with its place across
   * the face in metres (`uv`), on a face `w` by `h` metres.
   */
  private add(p: V3[], uv: [number, number][], w: number, h: number): void {
    const a = p[0];
    const e1 = [p[1][0] - a[0], p[1][1] - a[1], p[1][2] - a[2]];
    const e2 = [p[2][0] - a[0], p[2][1] - a[1], p[2][2] - a[2]];
    let nx = e1[1] * e2[2] - e1[2] * e2[1];
    let ny = e1[2] * e2[0] - e1[0] * e2[2];
    let nz = e1[0] * e2[1] - e1[1] * e2[0];
    const len = Math.hypot(nx, ny, nz) || 1;
    nx /= len;
    ny /= len;
    nz /= len;
    // Facing in? Then the other way round.
    const f = [0, 0, 0];
    for (const q of p) for (let k = 0; k < 3; k++) f[k] += q[k] / p.length;
    if (nx * (f[0] - this.inside[0]) + ny * (f[1] - this.inside[1]) + nz * (f[2] - this.inside[2]) < 0) {
      p = [...p].reverse();
      uv = [...uv].reverse();
      nx = -nx;
      ny = -ny;
      nz = -nz;
    }
    const base = this.position.length / 3;
    p.forEach((q, i) => {
      this.position.push(q[0], q[1], q[2]);
      this.normal.push(nx, ny, nz);
      this.tone.push(this.rgb[0], this.rgb[1], this.rgb[2]);
      this.centre.push(this.cx, this.cz);
      this.face.push(uv[i][0], uv[i][1], w, h);
    });
    for (let i = 1; i + 1 < p.length; i++) this.index.push(base, base + i, base + i + 1);
  }

  /** A rectangle, corners in order round it: `w` metres from the first to the second, `h` from the second to the third. */
  private rect(p: V3[], w: number, h: number): void {
    this.add(
      p,
      [
        [0, 0],
        [w, 0],
        [w, h],
        [0, h],
      ],
      w,
      h,
    );
  }

  /** A box: its top, its underside and its four walls (each measured up from its foot). */
  private box(d: BlockDef): void {
    const [x0, y0, z0] = d.min;
    const [x1, y1, z1] = d.max;
    const dx = x1 - x0;
    const dy = y1 - y0;
    const dz = z1 - z0;
    this.inside = [(x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2];
    this.rect([[x0, y1, z0], [x1, y1, z0], [x1, y1, z1], [x0, y1, z1]], dx, dz);
    this.rect([[x0, y0, z0], [x1, y0, z0], [x1, y0, z1], [x0, y0, z1]], dx, dz);
    this.rect([[x0, y0, z0], [x0, y0, z1], [x0, y1, z1], [x0, y1, z0]], dz, dy);
    this.rect([[x1, y0, z0], [x1, y0, z1], [x1, y1, z1], [x1, y1, z0]], dz, dy);
    this.rect([[x0, y0, z0], [x1, y0, z0], [x1, y1, z0], [x0, y1, z0]], dx, dy);
    this.rect([[x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1]], dx, dy);
  }

  /** A ramp, rising from nothing at its low end to its full height at the high end: its slope, underside, high wall and two sides. */
  private ramp(d: BlockDef): void {
    const [x0, y0, z0] = d.min;
    const [x1, y1, z1] = d.max;
    const h = y1 - y0;
    // Laid out along the climb (u, from the low end) and across it (v); then put in place.
    let len: number;
    let wid: number;
    let at: (u: number, y: number, v: number) => V3;
    switch (d.ramp) {
      case 'x+':
        len = x1 - x0;
        wid = z1 - z0;
        at = (u, y, v) => [x0 + u, y, z0 + v];
        break;
      case 'x-':
        len = x1 - x0;
        wid = z1 - z0;
        at = (u, y, v) => [x1 - u, y, z0 + v];
        break;
      case 'z+':
        len = z1 - z0;
        wid = x1 - x0;
        at = (u, y, v) => [x0 + v, y, z0 + u];
        break;
      default:
        len = z1 - z0;
        wid = x1 - x0;
        at = (u, y, v) => [x0 + v, y, z1 - u];
        break;
    }
    this.inside = at((len * 2) / 3, y0 + h / 3, wid / 2);
    const slope = Math.hypot(len, h);
    this.rect([at(0, y0, 0), at(len, y1, 0), at(len, y1, wid), at(0, y0, wid)], slope, wid);
    this.rect([at(0, y0, 0), at(len, y0, 0), at(len, y0, wid), at(0, y0, wid)], len, wid);
    this.rect([at(len, y0, 0), at(len, y0, wid), at(len, y1, wid), at(len, y1, 0)], wid, h);
    for (const v of [0, wid]) {
      this.add(
        [at(0, y0, v), at(len, y0, v), at(len, y1, v)],
        [
          [0, 0],
          [len, 0],
          [len, h],
        ],
        len,
        h,
      );
    }
  }
}

/** Every block of a map, as one mesh. */
export class BlockMesh {
  readonly mesh: THREE.Mesh;

  constructor(defs: readonly BlockDef[], tones: readonly RGB[], uniforms: TerrainUniforms) {
    const b = new BlockFaces();
    for (const d of defs) b.block(d, tones[d.tone ?? 0] ?? tones[0] ?? [0.7, 0.7, 0.7]);
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.Float32BufferAttribute(b.position, 3));
    geo.setAttribute('normal', new THREE.Float32BufferAttribute(b.normal, 3));
    geo.setAttribute('tone', new THREE.Float32BufferAttribute(b.tone, 3));
    geo.setAttribute('centre', new THREE.Float32BufferAttribute(b.centre, 2));
    geo.setAttribute('face', new THREE.Float32BufferAttribute(b.face, 4));
    geo.setIndex(b.index);
    const material = new THREE.ShaderMaterial({
      vertexShader: VERT,
      fragmentShader: FRAG,
      uniforms: uniforms as unknown as Record<string, THREE.IUniform>,
    });
    this.mesh = new THREE.Mesh(geo, material);
    this.mesh.name = 'blocks';
    // (It sinks in the shader, which a bounding sphere would know nothing of.)
    this.mesh.frustumCulled = false;
    this.mesh.matrixAutoUpdate = false;
  }

  dispose(): void {
    this.mesh.removeFromParent();
    this.mesh.geometry.dispose();
    (this.mesh.material as THREE.Material).dispose();
  }
}
