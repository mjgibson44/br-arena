import { describe, expect, it } from 'vitest';
import { Lobby, MAX_GAMES, type Place, SAY_BAD, SAY_FULL, SAY_GONE, SAY_TOO_MANY } from '../server/lobby';
import type { NetMode, ServerMsg } from '../src/net/protocol';
import { TICK_DT } from '../src/sim/constants';
import { TEAMS_SCALE, buildTerrain } from '../src/sim/maps/duneSea';
import type { Heightfield } from '../src/sim/terrain';
import { NOBODY } from '../src/sim/types';

const terrains: Partial<Record<'small' | 'big', Heightfield>> = {};
const terrainFor = (mode: NetMode): Heightfield => {
  const big = mode === 'teams' || mode === 'duos';
  return (terrains[big ? 'big' : 'small'] ??= buildTerrain(big ? TEAMS_SCALE : 1));
};

/** Somebody's end of the line: everything they have been told. */
class Inbox {
  readonly got: ServerMsg[] = [];
  readonly peer = { send: (m: ServerMsg) => this.got.push(JSON.parse(JSON.stringify(m)) as ServerMsg) };
  last<T extends ServerMsg['t']>(t: T): Extract<ServerMsg, { t: T }> | undefined {
    for (let i = this.got.length - 1; i >= 0; i--) if (this.got[i].t === t) return this.got[i] as Extract<ServerMsg, { t: T }>;
    return undefined;
  }
  has(t: ServerMsg['t']): boolean {
    return this.got.some((m) => m.t === t);
  }
}

/** A server's games on a made-up clock, run as the real one runs them. */
class Server {
  time = 0;
  readonly lobby: Lobby;
  constructor(max = MAX_GAMES) {
    this.lobby = new Lobby(terrainFor, max, () => 4242, () => this.time);
  }
  run(seconds: number): void {
    for (let i = 0, n = Math.round(seconds / TICK_DT); i < n; i++) {
      this.time += TICK_DT;
      this.lobby.tick();
    }
  }
  host(mode: NetMode, game = '', name = '', bots = true, hard = false): [Place, Inbox] {
    const inbox = new Inbox();
    const got = this.lobby.host(inbox.peer, { t: 'host', game, mode, bots, hard, name });
    if (typeof got === 'string') throw new Error(got);
    return [got, inbox];
  }
  join(id: number, name = ''): [Place, Inbox] {
    const inbox = new Inbox();
    const got = this.lobby.join(inbox.peer, { t: 'join', id, name });
    if (typeof got === 'string') throw new Error(got);
    return [got, inbox];
  }
}

describe('the server browser', () => {
  it('lists a game by the name it was given, run by whoever made it, until the last person leaves', () => {
    const server = new Server();
    expect(server.lobby.list()).toEqual({ online: true, games: [] });
    const [a] = server.host('royale', '  Friday   <night>  ', 'Brett');
    const games = server.lobby.list().games;
    expect(games).toHaveLength(1);
    expect(games[0]).toMatchObject({ id: a.id, name: 'Friday night', mode: 'royale', bots: true, hard: false, n: 1, max: 6, playing: false, host: 'Brett' });
    // A second joins it; when the one who made it goes, the game is the second's, and still listed.
    const [b] = server.join(a.id, 'Mike');
    expect(server.lobby.list().games[0].n).toBe(2);
    server.lobby.leave(a);
    expect(server.lobby.list().games[0]).toMatchObject({ n: 1, host: 'Mike' });
    server.lobby.leave(b);
    expect(server.lobby.list().games).toEqual([]);
    expect(server.lobby.rooms.size).toBe(0);
  });

  it('names a game after whoever made it if they did not name it, and calls nameless people by number', () => {
    const server = new Server();
    server.host('deathmatch', '', 'Brett');
    server.host('duos', '   ', '');
    const names = server.lobby.list().games.map((g) => [g.name, g.host]);
    expect(names).toContainEqual(["Brett's game", 'Brett']);
    expect(names).toContainEqual(["Player 1's game", 'Player 1']);
  });

  it('waits in a battle royale lobby until whoever runs it starts the match, with no countdown', () => {
    const server = new Server();
    const [a, ia] = server.host('royale', 'Pit party', 'Host');
    server.run(1);
    // Alone with bots is enough to start, but nothing starts by itself.
    expect(a.room.world).toBeNull();
    let wait = ia.last('wait')!;
    expect(wait).toMatchObject({ game: 'Pit party', n: 1, need: 1, max: 6, host: true, names: ['Host'] });
    expect(wait.in).toBeUndefined();
    const [b, ib] = server.join(a.id, 'Guest');
    const [, ic] = server.join(a.id);
    server.run(30);
    expect(a.room.world).toBeNull();
    expect(ib.last('wait')).toMatchObject({ host: false, names: ['Host', 'Guest', 'Player 3'], n: 3 });
    expect(ib.last('wait')!.in).toBeUndefined();
    // Somebody else asking to start it does nothing.
    a.room.receive(b.human, { t: 'begin' });
    expect(a.room.world).toBeNull();
    // Whoever runs it starts it, for all three.
    a.room.receive(a.human, { t: 'begin' });
    expect(a.room.world).toBeTruthy();
    for (const inbox of [ia, ib, ic]) expect(inbox.last('start')).toMatchObject({ mode: 'royale', game: 'Pit party' });
    expect(server.lobby.list().games[0].playing).toBe(true);
    // Someone joining now is in the next one, and is told so.
    const [d, id] = server.join(a.id, 'Late');
    expect(d.human.id).toBe(NOBODY);
    wait = id.last('wait')!;
    expect(wait.busy).toBe(true);
    expect(id.has('start')).toBe(false);
  });

  it('hands the lobby to whoever has been in it longest when the one running it leaves', () => {
    const server = new Server();
    const [a] = server.host('teams', 'Squads', 'First');
    const [b, ib] = server.join(a.id, 'Second');
    server.join(a.id, 'Third');
    expect(ib.last('wait')!.host).toBe(false);
    server.lobby.leave(a);
    expect(ib.last('wait')).toMatchObject({ host: true, names: ['Second', 'Third'] });
    expect(server.lobby.list().games[0].host).toBe('Second');
    // (And the one who left can no longer start it.)
    a.room.receive(a.human, { t: 'begin' });
    expect(a.room.world).toBeNull();
    b.room.receive(b.human, { t: 'begin' });
    expect(b.room.world).toBeTruthy();
  });

  it('gives the lobby to whoever is waiting when everyone playing leaves mid-match, without starting by itself', () => {
    const server = new Server();
    const [a] = server.host('royale', 'Midway', 'A');
    a.room.receive(a.human, { t: 'begin' });
    expect(a.room.world).toBeTruthy();
    const [b, ib] = server.join(a.id, 'B');
    expect(ib.last('wait')!.busy).toBe(true);
    server.lobby.leave(a);
    expect(b.room.world).toBeNull();
    expect(ib.last('wait')).toMatchObject({ host: true, names: ['B'], n: 1 });
    expect(ib.last('wait')!.busy).toBeUndefined();
    server.run(20);
    expect(b.room.world).toBeNull();
    expect(ib.has('start')).toBe(false);
    b.room.receive(b.human, { t: 'begin' });
    expect(b.room.world).toBeTruthy();
  });

  it('shows the end of a match for 30 seconds, then puts everyone back in the lobby for whoever runs it to start the next', () => {
    const server = new Server();
    const [a, ia] = server.host('royale', 'Again', 'A', false);
    const [b, ib] = server.join(a.id, 'B');
    a.room.receive(a.human, { t: 'begin' });
    const first = a.room.world!;
    const [c, ic] = server.join(a.id, 'C');
    expect(c.human.id).toBe(NOBODY);
    expect(ic.last('wait')!.busy).toBe(true);
    // B goes: A has won. A hears that the end stays up for half a minute, and that the next is theirs to start.
    server.lobby.leave(b);
    server.run(0.2);
    expect(first.over).toBe(true);
    expect(ia.last('over')).toMatchObject({ in: 30, next: 'lobby', host: true, by: 'A' });
    expect(ib.has('over')).toBe(false);
    // Whoever is waiting in the lobby can see that it is decided.
    expect(ic.last('wait')!.busy).toBeUndefined();
    server.run(20);
    expect(a.room.world).toBe(first);
    server.run(11);
    // Back in the lobby, and nothing starts by itself.
    expect(a.room.world).toBeNull();
    expect(a.human.id).toBe(NOBODY);
    expect(ia.last('wait')).toMatchObject({ game: 'Again', host: true, n: 2 });
    server.run(30);
    expect(ia.got.filter((m) => m.t === 'start')).toHaveLength(1);
    a.room.receive(a.human, { t: 'begin' });
    expect(a.room.world).not.toBe(first);
    expect(ic.last('start')).toMatchObject({ game: 'Again' });
  });

  it('lets only whoever runs the game start another at the end, and anyone go back to the lobby', () => {
    const server = new Server();
    const [a, ia] = server.host('royale', 'Rematch', 'A', false);
    const [b, ib] = server.join(a.id, 'B');
    const [c, ic] = server.join(a.id, 'C');
    a.room.receive(a.human, { t: 'begin' });
    const first = a.room.world!;
    expect(ia.last('start')!.m).toBe(1);
    // C goes back to the lobby too soon: not while the match is on.
    c.room.receive(c.human, { t: 'lobby' });
    expect(c.human.id).not.toBe(NOBODY);
    // B and C are knocked out of it.
    first.drop(b.human.id);
    first.drop(c.human.id);
    server.run(0.2);
    expect(first.over).toBe(true);
    expect(ib.last('over')).toMatchObject({ host: false, by: 'A' });
    // B asks for another: not theirs to ask.
    b.room.receive(b.human, { t: 'again' });
    expect(a.room.world).toBe(first);
    // C would rather wait in the lobby.
    c.room.receive(c.human, { t: 'lobby' });
    expect(c.human.id).toBe(NOBODY);
    expect(ic.last('wait')).toMatchObject({ game: 'Rematch', n: 3 });
    expect(a.room.world).toBe(first);
    // A starts the next, with everyone in it.
    a.room.receive(a.human, { t: 'again' });
    expect(a.room.world).not.toBe(first);
    for (const inbox of [ia, ib, ic]) expect(inbox.last('start')!.m).toBe(2);
  });

  it('takes no notice of commands meant for an earlier match', () => {
    const server = new Server();
    const [a] = server.host('deathmatch', 'Stale', 'A');
    const room = a.room;
    const human = a.human;
    expect(room.world).toBeTruthy();
    // Still on their way from match 0: a long way along, and holding the burst.
    room.receive(human, { t: 'cmd', c: [[5000, 1, 0, 0, 0, 0]], m: 0 });
    room.receive(human, { t: 'cmd', c: [[1, 1, 0, 0, 0, 0]], m: 1 });
    server.run(0.1);
    expect(human.ack).toBe(1);
  });

  it('goes on to the next deathmatch 30 seconds after one is won, and lets people join while it is on', () => {
    const server = new Server();
    const [a, ia] = server.host('deathmatch', 'Arena', 'A');
    const first = a.room.world!;
    server.run(1);
    const [b, ib] = server.join(a.id, 'B');
    expect(ib.last('start')).toMatchObject({ game: 'Arena', m: 1 });
    expect(b.human.id).not.toBe(NOBODY);
    first.over = true;
    server.run(0.1);
    expect(ia.last('over')).toMatchObject({ next: 'match', host: true });
    expect(ib.last('over')).toMatchObject({ next: 'match', host: false, by: 'A' });
    // Someone arriving now is told how long is left.
    const [, ic] = server.join(a.id, 'C');
    expect(ic.last('over')!.in).toBeLessThanOrEqual(30);
    server.run(31);
    expect(a.room.world).not.toBe(first);
    expect(ib.last('start')!.m).toBe(2);
  });

  it('needs two people before a game without bots can be started', () => {
    const server = new Server();
    const [a, ia] = server.host('royale', 'Just us', 'A', false);
    expect(ia.last('wait')).toMatchObject({ need: 2, n: 1, host: true });
    expect(ia.last('wait')!.hard).toBeUndefined();
    a.room.receive(a.human, { t: 'begin' });
    expect(a.room.world).toBeNull();
    server.join(a.id, 'B');
    a.room.receive(a.human, { t: 'begin' });
    expect(a.room.world).toBeTruthy();
    expect(a.room.world!.players).toBe(2);
  });

  it('starts a deathmatch the moment it is made, and lets people drop in', () => {
    const server = new Server();
    const [a, ia] = server.host('deathmatch', 'Open arena', 'A', true, true);
    expect(a.room.world).toBeTruthy();
    expect(ia.last('start')).toMatchObject({ mode: 'deathmatch', game: 'Open arena', hard: true });
    expect(server.lobby.list().games[0]).toMatchObject({ playing: true, hard: true, bots: true });
    const [b, ib] = server.join(a.id, 'B');
    expect(b.human.id).not.toBe(NOBODY);
    expect(ib.last('start')).toMatchObject({ game: 'Open arena' });
  });

  it('says why when a game cannot be joined or made', () => {
    const server = new Server(2);
    const [a] = server.host('royale', 'Full house');
    for (let i = 0; i < 5; i++) server.join(a.id);
    expect(server.lobby.list().games[0].n).toBe(6);
    expect(server.lobby.join(new Inbox().peer, { t: 'join', id: a.id })).toBe(SAY_FULL);
    expect(server.lobby.join(new Inbox().peer, { t: 'join', id: 999 })).toBe(SAY_GONE);
    expect(server.lobby.join(new Inbox().peer, { t: 'join', id: 'x' as unknown as number })).toBe(SAY_GONE);
    expect(server.lobby.host(new Inbox().peer, { t: 'host', game: 'x', mode: 'chess' as NetMode })).toBe(SAY_BAD);
    server.host('duos');
    expect(server.lobby.list().full).toBe(true);
    expect(server.lobby.host(new Inbox().peer, { t: 'host', game: 'one too many', mode: 'royale' })).toBe(SAY_TOO_MANY);
    // The full one is listed after the one that can still be joined.
    expect(server.lobby.list().games.map((g) => g.name)).toEqual(["Player 1's game", 'Full house']);
  });

  it('runs several games at once, each its own match', () => {
    const server = new Server();
    const [a] = server.host('royale', 'One');
    const [b] = server.host('royale', 'Two');
    a.room.receive(a.human, { t: 'begin' });
    b.room.receive(b.human, { t: 'begin' });
    const before = [a.room.world!.tick, b.room.world!.tick];
    server.run(1);
    expect(a.room.world).not.toBe(b.room.world);
    expect(a.room.world!.tick - before[0]).toBe(120);
    expect(b.room.world!.tick - before[1]).toBe(120);
  });
});
