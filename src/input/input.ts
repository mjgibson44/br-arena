// Keyboard and mouse input.
//
// Mouse look is applied the instant a mouse event arrives (not once per
// simulation tick) so the view never lags the hand; everything else is
// sampled into a UserCmd each tick.

import { type UserCmd, W_LASER, W_ORB, W_RAIL, W_ROCKET, W_SHOTGUN, type WeaponId } from '../sim/types';
import type { Settings } from '../ui/settings';

const DEG = Math.PI / 180;
const PITCH_LIMIT = 89 * DEG;
/** Degrees per mouse count at sensitivity 1. */
const M_YAW = 0.022;
/** How long a fire press is remembered if the weapon isn't ready yet. */
const ATTACK_BUFFER = 0.15;

/** The Arena's weapons, in the order of the keys 1 to 5 (and of the wheel): from close range out. */
export const WEAPON_KEYS: readonly WeaponId[] = [W_ORB, W_SHOTGUN, W_LASER, W_ROCKET, W_RAIL];
const DIGITS = ['Digit1', 'Digit2', 'Digit3', 'Digit4', 'Digit5'];

/** Mouse movement is ignored for this long after the pointer lock engages. */
const LOCK_SETTLE_MS = 150;

export type LockResult = 'ok' | 'unsupported' | 'blocked' | 'failed';

export class Input {
  yaw = 0;
  pitch = 0;
  /** True while the game should respond to input. */
  active = false;
  /** True if we hold a real pointer lock (false in fallback free-mouse mode). */
  pointerLocked = false;

  onLockChange?: (locked: boolean) => void;
  onLockError?: () => void;
  /** Keys that aren't gameplay state. */
  onAction?: (action: 'pause' | 'respawn' | 'restart') => void;
  /**
   * The Arena: Space boosts and Shift bursts, as in the Pit; left click fires the weapon in hand, the
   * right button zooms, and the number keys, the wheel and Q change weapons. (In the Pit each button
   * is a weapon.)
   */
  arena = false;
  /** The right button is held, in the Arena: the view is zoomed in. */
  zoomHeld = false;
  /** How much a movement of the mouse turns the view, as a fraction of usual: less while zoomed. */
  lookScale = 1;

  private readonly canvas: HTMLCanvasElement;
  private readonly settings: Settings;
  private readonly down = new Set<string>();
  /** Order keys were pressed in, for last-pressed-wins on opposing directions. */
  private pressSeq = 0;
  private readonly pressedAt = new Map<string, number>();
  private fireHeld = false;
  private pulseHeld = false;
  private attackBuffer = 0;
  /** A weapon asked for by its key (a WeaponId), or -1; and steps through them asked for by the wheel. */
  private wantWeapon = -1;
  private weaponSteps = 0;
  private wantLast = false;
  /** The weapon in hand before the last change, for Q. */
  private lastWeapon = -1;
  private ignoreMovesUntil = 0;
  private firstMoveAfterLock = false;
  /** This browser reports pointer-lock failure through the request's promise. */
  private lockUsesPromise = false;

  constructor(canvas: HTMLCanvasElement, settings: Settings) {
    this.canvas = canvas;
    this.settings = settings;

    document.addEventListener('pointerlockchange', () => {
      this.pointerLocked = document.pointerLockElement === canvas;
      // Browsers can deliver one bogus, very large movement as the lock
      // engages (the cursor being repositioned). Skip a beat so the view
      // doesn't lurch on start or resume.
      if (this.pointerLocked) {
        this.ignoreMovesUntil = performance.now() + LOCK_SETTLE_MS;
        this.firstMoveAfterLock = true;
      }
      this.onLockChange?.(this.pointerLocked);
    });
    document.addEventListener('pointerlockerror', () => {
      // Browsers that return a promise from requestPointerLock report failure
      // there (and fire this event as well, which must not count twice); on
      // those that don't, this event is the only signal.
      if (!this.lockUsesPromise) this.onLockError?.();
    });

    document.addEventListener('mousemove', (e) => this.onMouseMove(e));
    document.addEventListener('mousedown', (e) => this.onMouseButton(e, true));
    document.addEventListener('mouseup', (e) => this.onMouseButton(e, false));
    document.addEventListener('contextmenu', (e) => {
      if (this.active) e.preventDefault();
    });
    document.addEventListener('keydown', (e) => this.onKey(e, true));
    document.addEventListener('keyup', (e) => this.onKey(e, false));
    document.addEventListener(
      'wheel',
      (e) => {
        if (!this.active || !this.arena || e.deltaY === 0) return;
        this.weaponSteps += e.deltaY > 0 ? 1 : -1;
      },
      { passive: true },
    );
    window.addEventListener('blur', () => this.releaseAll());
    document.addEventListener('visibilitychange', () => {
      if (document.hidden) this.releaseAll();
    });
  }

  /**
   * Ask the browser to capture the mouse. Must be called from a user gesture.
   * Raw (unaccelerated) input is requested where the browser supports it.
   *
   *   'ok'          - granted, or pending: pointerlockchange will follow
   *   'unsupported' - this browser has no pointer lock
   *   'blocked'     - the page is not allowed to capture (sandboxed frame)
   *   'failed'      - refused for now; worth trying again
   */
  async requestLock(): Promise<LockResult> {
    const el = this.canvas as HTMLCanvasElement & {
      requestPointerLock(options?: { unadjustedMovement?: boolean }): Promise<void> | void;
    };
    if (typeof el.requestPointerLock !== 'function') return 'unsupported';
    try {
      const pending = el.requestPointerLock({ unadjustedMovement: true });
      if (pending && typeof pending.then === 'function') {
        this.lockUsesPromise = true;
        await pending;
      }
      return 'ok';
    } catch (err) {
      const name = err instanceof DOMException ? err.name : '';
      const message = err instanceof Error ? err.message.toLowerCase() : '';
      if (name === 'NotSupportedError') {
        // Raw input unsupported on this platform: fall back to the default mode.
        try {
          await el.requestPointerLock();
          return 'ok';
        } catch {
          return 'failed';
        }
      }
      if (message.includes('sandbox')) return 'blocked';
      return 'failed';
    }
  }

  releaseLock(): void {
    if (document.pointerLockElement) document.exitPointerLock();
  }

  releaseAll(): void {
    this.down.clear();
    this.pressedAt.clear();
    this.fireHeld = false;
    this.pulseHeld = false;
    this.zoomHeld = false;
    this.attackBuffer = 0;
    this.wantWeapon = -1;
    this.weaponSteps = 0;
    this.wantLast = false;
  }

  /** Called when a shot actually fires, so a buffered press isn't used twice. */
  consumeAttack(): void {
    this.attackBuffer = 0;
  }

  setView(yaw: number, pitch: number): void {
    this.yaw = yaw;
    this.pitch = pitch;
  }

  /**
   * Sample the current input state into a command for one simulation tick. In the Arena, `carry` is
   * what the player has and holds, for working out which weapon a key or the wheel asks for.
   */
  buildCmd(cmd: UserCmd, dt: number, carry?: { arms: readonly number[]; weapon: number }): void {
    cmd.forward = this.axis('KeyW', 'ArrowUp', 'KeyS', 'ArrowDown');
    cmd.right = this.axis('KeyD', 'ArrowRight', 'KeyA', 'ArrowLeft');
    const shift = this.down.has('ShiftLeft') || this.down.has('ShiftRight');
    cmd.weapon = -1;
    if (this.arena) {
      // As in the pit: Space is the booster and Shift the burst. There is no ski key: you run.
      cmd.ski = false;
      cmd.boost = this.down.has('Space');
      cmd.burst = shift;
      cmd.pulse = false;
      if (carry) cmd.weapon = this.chooseWeapon(carry);
    } else {
      // You are always skiing: there is one movement key, and it is the booster.
      cmd.ski = true;
      cmd.boost = this.down.has('Space');
      cmd.burst = shift;
      cmd.pulse = this.pulseHeld;
    }
    cmd.attack = this.fireHeld || this.attackBuffer > 0;
    cmd.yaw = this.yaw;
    cmd.pitch = this.pitch;
    if (this.attackBuffer > 0) this.attackBuffer -= dt;
  }

  /** The weapon the keys and wheel have asked for since the last tick, if it is one that is carried and not in hand; or -1. */
  private chooseWeapon(carry: { arms: readonly number[]; weapon: number }): number {
    const has = (w: number): boolean => w >= 0 && (carry.arms[w] ?? -1) >= 0;
    let want = -1;
    if (this.wantWeapon >= 0) want = this.wantWeapon;
    else if (this.wantLast) want = this.lastWeapon;
    else if (this.weaponSteps !== 0) {
      // Round the weapons carried, in the order of their keys.
      const owned = WEAPON_KEYS.filter(has);
      const at = owned.indexOf(carry.weapon as WeaponId);
      if (owned.length > 1 && at >= 0) want = owned[(((at + this.weaponSteps) % owned.length) + owned.length) % owned.length];
    }
    this.wantWeapon = -1;
    this.wantLast = false;
    this.weaponSteps = 0;
    if (!has(want) || want === carry.weapon) return -1;
    this.lastWeapon = carry.weapon;
    return want;
  }

  /** A new match: nothing is left over from the last one's weapons. */
  resetWeapons(): void {
    this.wantWeapon = -1;
    this.weaponSteps = 0;
    this.wantLast = false;
    this.lastWeapon = -1;
  }

  /** +1 / -1 / 0 for a pair of opposing directions; the most recent press wins. */
  private axis(posA: string, posB: string, negA: string, negB: string): number {
    const pos = Math.max(this.heldSeq(posA), this.heldSeq(posB));
    const neg = Math.max(this.heldSeq(negA), this.heldSeq(negB));
    if (pos === 0 && neg === 0) return 0;
    return pos > neg ? 1 : -1;
  }

  private heldSeq(code: string): number {
    return this.down.has(code) ? (this.pressedAt.get(code) ?? 0) : 0;
  }

  private onMouseMove(e: MouseEvent): void {
    if (!this.active || performance.now() < this.ignoreMovesUntil) return;
    const dx = e.movementX;
    const dy = e.movementY;
    // Some browsers occasionally report a single absurd delta; drop it.
    if (Math.abs(dx) > 3000 || Math.abs(dy) > 3000) return;
    if (this.firstMoveAfterLock) {
      // Belt and braces for the repositioning jump, should it arrive late:
      // nobody's first motion after clicking Play is a huge single step.
      this.firstMoveAfterLock = false;
      if (Math.abs(dx) + Math.abs(dy) > 300) return;
    }
    const s = this.settings.sensitivity * M_YAW * DEG * this.lookScale;
    this.yaw -= dx * s;
    this.pitch -= dy * s * (this.settings.invertY ? -1 : 1);
    if (this.pitch > PITCH_LIMIT) this.pitch = PITCH_LIMIT;
    else if (this.pitch < -PITCH_LIMIT) this.pitch = -PITCH_LIMIT;
    if (this.yaw > Math.PI) this.yaw -= Math.PI * 2;
    else if (this.yaw < -Math.PI) this.yaw += Math.PI * 2;
  }

  private onMouseButton(e: MouseEvent, isDown: boolean): void {
    if (!this.active) {
      if (!isDown) {
        this.fireHeld = false;
        this.pulseHeld = false;
        this.zoomHeld = false;
      }
      return;
    }
    if (e.button === 0) {
      this.fireHeld = isDown;
      if (isDown) this.attackBuffer = ATTACK_BUFFER;
    } else if (e.button === 2) {
      this.pulseHeld = isDown;
      this.zoomHeld = isDown;
    }
    e.preventDefault();
  }

  private onKey(e: KeyboardEvent, isDown: boolean): void {
    if (!isDown) {
      this.down.delete(e.code);
      return;
    }
    if (e.code === 'Escape') {
      // Browsers normally release a pointer lock on Escape themselves (and we
      // then hear about it through pointerlockchange), but ask anyway so the
      // key always works, including when there is no lock at all.
      if (this.active) this.onAction?.('pause');
      return;
    }
    if (!this.active) return;
    // Leave browser shortcuts alone.
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.code.startsWith('F') && e.code.length <= 3 && e.code !== 'F') return;
    e.preventDefault();
    if (e.repeat) return;

    this.down.add(e.code);
    this.pressedAt.set(e.code, ++this.pressSeq);

    switch (e.code) {
      case 'KeyK':
        this.onAction?.('respawn');
        break;
      case 'Enter':
      case 'NumpadEnter':
        this.onAction?.('restart');
        break;
      case 'KeyP':
        this.onAction?.('pause');
        break;
      case 'KeyQ':
        if (this.arena) this.wantLast = true;
        break;
      default: {
        const slot = DIGITS.indexOf(e.code);
        if (this.arena && slot >= 0 && slot < WEAPON_KEYS.length) this.wantWeapon = WEAPON_KEYS[slot];
      }
    }
  }
}
