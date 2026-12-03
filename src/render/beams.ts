// What the Arena's hitscan weapons look like: a line of light from the gun to
// wherever the shot stopped, fading out. The rail lance leaves a thick, slow
// to fade streak; the scatter gun a spray of thin tracers gone in a blink;
// the arc beam a flickering line renewed twenty times a second, which reads
// as one continuous beam while the trigger is held. Every beam on screen is
// one instanced draw call: a camera-facing ribbon, as the comet tails are.

import * as THREE from 'three';

type RGB = readonly [number, number, number];

const MAX_BEAMS = 160;

const VERT = /* glsl */ `
attribute vec3 iStart;
attribute vec3 iEnd;
attribute vec4 iColor;
attribute float iWidth;
varying float vAcross;
varying vec4 vColor;
void main() {
  vec3 a = (viewMatrix * vec4(iStart, 1.0)).xyz;
  vec3 b = (viewMatrix * vec4(iEnd, 1.0)).xyz;
  vec3 p = mix(a, b, position.y + 0.5);
  vec3 side = cross(b - a, p);
  float len = length(side);
  side = len > 1e-6 ? side / len : vec3(1.0, 0.0, 0.0);
  // Never thinner than a pixel or two, however far off.
  float w = max(iWidth, length(p) * 0.0016);
  p += side * (w * position.x);
  vAcross = position.x;
  vColor = iColor;
  gl_Position = projectionMatrix * vec4(p, 1.0);
}
`;

const FRAG = /* glsl */ `
varying float vAcross;
varying vec4 vColor;
void main() {
  float x = min(abs(vAcross), 1.0);
  float glow = (1.0 - x) * (1.0 - x);
  float core = 1.0 - smoothstep(0.1, 0.35, x);
  gl_FragColor = vec4((vColor.rgb * glow + mix(vColor.rgb, vec3(1.0), 0.8) * core) * vColor.a, 1.0);
}
`;

interface Beam {
  sx: number;
  sy: number;
  sz: number;
  ex: number;
  ey: number;
  ez: number;
  color: RGB;
  width: number;
  life: number;
  maxLife: number;
}

export class BeamViews {
  readonly mesh: THREE.Mesh;
  private readonly geometry: THREE.InstancedBufferGeometry;
  private readonly starts: THREE.InstancedBufferAttribute;
  private readonly ends: THREE.InstancedBufferAttribute;
  private readonly colors: THREE.InstancedBufferAttribute;
  private readonly widths: THREE.InstancedBufferAttribute;
  private readonly beams: Beam[] = [];

  constructor(scene: THREE.Scene) {
    const strip = new THREE.PlaneGeometry(2, 1, 1, 1);
    const geo = new THREE.InstancedBufferGeometry();
    geo.index = strip.index;
    geo.setAttribute('position', strip.getAttribute('position'));
    this.starts = new THREE.InstancedBufferAttribute(new Float32Array(MAX_BEAMS * 3), 3);
    this.ends = new THREE.InstancedBufferAttribute(new Float32Array(MAX_BEAMS * 3), 3);
    this.colors = new THREE.InstancedBufferAttribute(new Float32Array(MAX_BEAMS * 4), 4);
    this.widths = new THREE.InstancedBufferAttribute(new Float32Array(MAX_BEAMS), 1);
    for (const a of [this.starts, this.ends, this.colors, this.widths]) a.setUsage(THREE.DynamicDrawUsage);
    geo.setAttribute('iStart', this.starts);
    geo.setAttribute('iEnd', this.ends);
    geo.setAttribute('iColor', this.colors);
    geo.setAttribute('iWidth', this.widths);
    geo.instanceCount = 0;
    this.geometry = geo;
    this.mesh = new THREE.Mesh(
      geo,
      new THREE.ShaderMaterial({
        vertexShader: VERT,
        fragmentShader: FRAG,
        transparent: true,
        depthWrite: false,
        blending: THREE.AdditiveBlending,
        side: THREE.DoubleSide,
      }),
    );
    this.mesh.frustumCulled = false;
    this.mesh.renderOrder = 18;
    this.mesh.visible = false;
    this.mesh.name = 'beams';
    scene.add(this.mesh);
  }

  /** A beam from (sx, sy, sz) to (ex, ey, ez), `width` metres either side of its middle, gone in `life` seconds. */
  add(sx: number, sy: number, sz: number, ex: number, ey: number, ez: number, color: RGB, width: number, life: number): void {
    let b = this.beams.find((q) => q.life <= 0);
    if (!b) {
      if (this.beams.length >= MAX_BEAMS) return;
      b = { sx: 0, sy: 0, sz: 0, ex: 0, ey: 0, ez: 0, color, width, life: 0, maxLife: 1 };
      this.beams.push(b);
    }
    b.sx = sx;
    b.sy = sy;
    b.sz = sz;
    b.ex = ex;
    b.ey = ey;
    b.ez = ez;
    b.color = color;
    b.width = width;
    b.life = life;
    b.maxLife = life;
  }

  clear(): void {
    for (const b of this.beams) b.life = 0;
  }

  update(dt: number): void {
    const s = this.starts.array as Float32Array;
    const e = this.ends.array as Float32Array;
    const c = this.colors.array as Float32Array;
    const w = this.widths.array as Float32Array;
    let n = 0;
    for (const b of this.beams) {
      if (b.life <= 0) continue;
      const f = b.life / b.maxLife;
      b.life -= dt;
      s[n * 3] = b.sx;
      s[n * 3 + 1] = b.sy;
      s[n * 3 + 2] = b.sz;
      e[n * 3] = b.ex;
      e[n * 3 + 1] = b.ey;
      e[n * 3 + 2] = b.ez;
      c[n * 4] = b.color[0];
      c[n * 4 + 1] = b.color[1];
      c[n * 4 + 2] = b.color[2];
      c[n * 4 + 3] = f * f;
      // (Thinning as it fades.)
      w[n] = b.width * (0.4 + 0.6 * f);
      n++;
    }
    this.geometry.instanceCount = n;
    this.mesh.visible = n > 0;
    if (n > 0) {
      this.starts.needsUpdate = true;
      this.ends.needsUpdate = true;
      this.colors.needsUpdate = true;
      this.widths.needsUpdate = true;
    }
  }
}
