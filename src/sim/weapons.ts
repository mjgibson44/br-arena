import { W_LASER, W_ORB, W_RAIL, W_ROCKET, W_SHOTGUN, type WeaponId } from './types';

export interface WeaponDef {
  id: WeaponId;
  name: string;
  /** Seconds between shots. */
  refire: number;
  /** Projectile speed, m/s. */
  speed: number;
  /** Damage on a direct hit. */
  damage: number;
  /** Maximum splash damage, falling off linearly to `splashMin` times that at splashRadius (and nothing beyond). */
  splashDamage: number;
  splashRadius: number;
  splashMin: number;
  /** How hard its damage shoves: a multiplier on the knockback each point of damage gives. */
  knock: number;
  /**
   * Projectile radius when testing against targets. World collision always
   * uses a point so shots never snag on corners you are peeking around.
   */
  hitRadius: number;
  /** Seconds before an unexploded projectile is removed. */
  lifetime: number;
  /**
   * Fraction of the shooter's velocity added to the projectile. Zero keeps
   * shots exactly on the crosshair; at skiing speeds some inheritance is what
   * stops you outrunning your own shots.
   */
  inherit: number;
  /**
   * A shot does its full damage out to this distance from where it was
   * fired, then less with every metre...
   */
  range: number;
  /** ...down to this fraction of it at FALLOFF_SPAN times that distance, and beyond. */
  minDamage: number;
  /**
   * How fast a shot falls (m/s^2): zero flies dead straight, anything more
   * makes an arc, which has to be allowed for at range.
   */
  drop: number;
  /** Signature colour for effects and UI. */
  color: number;
  /**
   * Arena weapons that hit the instant they are fired, along a straight
   * line, out to `reach` metres and no further (`speed`, `drop`, `lifetime`
   * and `inherit` mean nothing for these). `pellets` rays at once, spread
   * over a cone `spread` radians across.
   */
  hitscan?: boolean;
  reach?: number;
  pellets?: number;
  spread?: number;
  /** A short name for the weapon bar. */
  short: string;
}

/** Damage has finished falling off at this many times a weapon's full-damage range. */
export const FALLOFF_SPAN = 3;

/** The fraction of its damage a shot still does after travelling `distance` metres. */
export function damageAt(def: Pick<WeaponDef, 'range' | 'minDamage'>, distance: number): number {
  if (distance <= def.range) return 1;
  const k = (distance - def.range) / (def.range * (FALLOFF_SPAN - 1));
  return k >= 1 ? def.minDamage : 1 - (1 - def.minDamage) * k;
}

/**
 * Stock weapon definitions. Each World takes its own copy (so they can be
 * re-tuned per match); use `world.weapons` for anything gameplay-related.
 *
 * Everything here happens fast and far apart, so shots are quick, and the
 * orbs carry half of the shooter's own velocity. Each weapon has a distance
 * it is good out to: the blast further than the repeater.
 */
export const WEAPONS: readonly Readonly<WeaponDef>[] = [
  {
    // A heavy ball of light that falls as it flies and bursts with a big
    // splash. Aim at the ground where targets are going to be, and aim high at range.
    id: W_ROCKET,
    name: 'Blast Orb',
    refire: 1.0,
    speed: 150,
    // (Two thirds of what it once hit for, with knockback to make up for it, so blast jumps go as far.)
    damage: 66,
    splashDamage: 66,
    splashRadius: 10,
    splashMin: 0.2,
    knock: 1.5,
    hitRadius: 0.3,
    lifetime: 8,
    inherit: 0.5,
    range: 140,
    minDamage: 0.4,
    drop: 18,
    color: 0xff7a2a,
    short: 'Blast',
  },
  {
    // Rapid stream of small, quick orbs that fall away fast: rewards tracking, up close.
    id: W_ORB,
    name: 'Pulse Repeater',
    refire: 0.1,
    speed: 200,
    // (No splash at all: it has to hit.)
    damage: 10,
    splashDamage: 0,
    splashRadius: 0,
    splashMin: 0,
    knock: 1,
    hitRadius: 0.25,
    lifetime: 3,
    inherit: 0.5,
    range: 60,
    minDamage: 0.3,
    // (It falls away fast: on line up close, well under it by the middle distance.)
    drop: 40,
    color: 0x3fe8ff,
    short: 'Repeater',
  },
  {
    // Arena: a lance of light that is there the moment you fire, dead
    // straight, as far as you can see. Slow to fire again: every shot counts.
    // (A hit is worth what a blast orb's direct hit is, at its best.)
    id: W_RAIL,
    name: 'Rail Lance',
    refire: 1.4,
    speed: 0,
    damage: 66,
    splashDamage: 0,
    splashRadius: 0,
    splashMin: 0,
    knock: 1.2,
    hitRadius: 0,
    lifetime: 0,
    inherit: 0,
    range: 400,
    minDamage: 1,
    drop: 0,
    color: 0xff4f8b,
    hitscan: true,
    reach: 900,
    pellets: 1,
    spread: 0,
    short: 'Rail',
  },
  {
    // Arena: a blast of pellets that land at once. All of them, up close,
    // are a blast orb's direct hit; across a room, a scratch.
    id: W_SHOTGUN,
    name: 'Scatter Gun',
    refire: 0.95,
    speed: 0,
    damage: 6,
    splashDamage: 0,
    splashRadius: 0,
    splashMin: 0,
    knock: 1.4,
    hitRadius: 0,
    lifetime: 0,
    inherit: 0,
    range: 14,
    minDamage: 0.15,
    drop: 0,
    color: 0xffe066,
    hitscan: true,
    reach: 80,
    pellets: 11,
    spread: 0.14,
    short: 'Scatter',
  },
  {
    // Arena: a steady beam, like a lightning gun: hold it on them. It
    // reaches only so far, and not a metre further. (Held on, it does what
    // the repeater does when every orb hits, and no more.)
    id: W_LASER,
    name: 'Arc Beam',
    refire: 0.05,
    speed: 0,
    damage: 5,
    splashDamage: 0,
    splashRadius: 0,
    splashMin: 0,
    knock: 0.5,
    hitRadius: 0,
    lifetime: 0,
    inherit: 0,
    range: 34,
    minDamage: 1,
    drop: 0,
    color: 0x9dff5a,
    hitscan: true,
    reach: 34,
    pellets: 1,
    spread: 0,
    short: 'Arc',
  },
];
