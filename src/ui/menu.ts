// The menus: a stack of screens. Home asks single player or multiplayer; each leads on to its own
// choices; in a match, Esc brings up a short pause menu; and Settings is reachable from anywhere.

import { GAME_NAME_MAX, type GameInfo, type GameList, NAME_MAX, NET_MODES, NET_PLAYERS, type NetMode, type ServerMsg, cleanGameName, cleanName } from '../net/protocol';
import type { GameMode } from '../sim/types';
import { el } from './hud';
import { type CrosshairStyle, DEFAULT_SETTINGS, SETTING_RANGE, type Settings, saveSettings } from './settings';

export interface MenuCallbacks {
  /** Play single player in the chosen mode, or carry on with the match behind the menu. */
  onPlay(): void;
  /** A setting changed; apply it live. */
  onChange(): void;
  /** Start again from scratch in the chosen mode, and play. Online: the next match. */
  onNewMatch(): void;
  /** A setting that only takes effect at start-up changed: start again. */
  onRestart(): void;
  /** Make a game of your own on the server, called `game`, for other people to join from the list. */
  onHostGame(game: string, mode: NetMode, bots: boolean, hard: boolean): void;
  /** Join a game from the server's list. */
  onJoinGame(game: GameInfo): void;
  /** Whoever runs the game: start the match, with everyone in the lobby. */
  onBeginOnline(): void;
  /** Stop playing online, or stop waiting to. */
  onLeaveOnline(): void;
  /** Give up the single-player match in progress, and go back to choosing one. */
  onLeave(): void;
}

const CONTROLS: [string, string][] = [
  ['W A S D', 'Steer'],
  ['Mouse', 'Look'],
  ['Space', 'Boost — burns energy to climb and fly'],
  ['Shift', 'Burst — a shove the way you are steering; 15 s to recover'],
  ['Left click', 'Blast Orb'],
  ['Right click', 'Pulse Repeater — hold'],
  ['K', 'Respawn (deathmatch)'],
  ['Enter', 'New match, once a battle royale is over'],
  ['Esc', 'Menu'],
];

const MODES: [GameMode, string][] = [
  ['deathmatch', 'The open arena, against bots that shoot back. Shot down, you are back in five seconds. First to 20 kills.'],
  ['royale', 'Everyone for themselves. The ground falls away from the outside in. One spare life, another for each kill. Last one standing wins.'],
  ['duos', 'Battle royale in teams of two on a bigger bowl, each pair sharing one stock of lives. Last team standing wins.'],
  ['teams', 'Battle royale in teams of three on a bigger bowl, each team sharing one stock of lives. Last team standing wins.'],
];

const MODE_NAMES: Record<GameMode, string> = { deathmatch: 'Deathmatch', royale: 'Solo Royale', duos: 'Duos', teams: 'Team Royale' };

const BOTS: [name: string, on: boolean, hard: boolean, about: string][] = [
  ['Regular', true, false, 'Bots fill out the match, at their usual skill.'],
  ['Hard', true, true, 'Bots fill out the match. They open fire sooner, shoot a lot more, and hit a lot more of it.'],
  ['Off', false, false, 'Nobody but the people who join.'],
];

type OnlineState = 'hidden' | 'idle' | 'connecting' | 'waiting' | 'playing';
type Screen = 'home' | 'solo' | 'multi' | 'create' | 'lobby' | 'pause' | 'settings';

const SUBTITLE = 'Dune Sea · ski, boost and shoot across a vast pit of sand';

/** Typing in a box is typing, not playing: its keys go no further. */
function keepKeys(input: HTMLInputElement): void {
  for (const type of ['keydown', 'keyup', 'keypress'] as const) input.addEventListener(type, (e) => e.stopPropagation());
}

function textInput(className: string, max: number, placeholder: string): HTMLInputElement {
  const input = el('input', `name-input ${className}`);
  input.type = 'text';
  input.maxLength = max;
  input.placeholder = placeholder;
  input.autocomplete = 'off';
  input.spellcheck = false;
  keepKeys(input);
  return input;
}

export class Menu {
  readonly root: HTMLDivElement;
  private readonly settings: Settings;
  private readonly cb: MenuCallbacks;
  private readonly card: HTMLDivElement;
  private readonly note: HTMLDivElement;
  private readonly gear: HTMLButtonElement;
  private readonly screens = new Map<Screen, HTMLDivElement>();
  /** The screens open, the one on top showing; Back goes down one. */
  private stack: Screen[] = ['home'];
  /** Where the menu opens when there is no match to go back to. */
  private landing: Screen[] = ['home'];
  private shownAt = 0;
  private readonly refreshers: (() => void)[] = [];
  private ready = false;

  // home
  private loadingLine!: HTMLDivElement;
  private soloChoice!: HTMLButtonElement;
  private multiChoice!: HTMLButtonElement;
  private multiAbout!: HTMLSpanElement;
  // single player
  private playButton!: HTMLButtonElement;
  // multiplayer
  private online: OnlineState = 'hidden';
  private games: GameList | null = null;
  private gamesShown = '';
  private gamesBox!: HTMLDivElement;
  private newGameButton!: HTMLButtonElement;
  private fullNote!: HTMLDivElement;
  // making a game
  private hostMode: NetMode = 'royale';
  private hostBots = true;
  private hostHard = false;
  private gameNameInput!: HTMLInputElement;
  private createButton!: HTMLButtonElement;
  private createSummary!: HTMLDivElement;
  private botsAbout!: HTMLDivElement;
  private readonly createRefreshers: (() => void)[] = [];
  // the lobby, and the game being joined or played
  private lobbyBox!: HTMLDivElement;
  private gameLabel = '';
  private lobby: Extract<ServerMsg, { t: 'wait' }> | null = null;
  // the pause menu
  private sessionMode: GameMode | null = null;
  private sessionOver = false;
  private pauseKicker!: HTMLDivElement;
  private pauseTitle!: HTMLHeadingElement;
  private pauseSub!: HTMLDivElement;
  private pauseStack!: HTMLDivElement;

  constructor(parent: HTMLElement, settings: Settings, cb: MenuCallbacks) {
    this.settings = settings;
    this.cb = cb;
    this.root = el('div', 'menu');

    // Settings, in the top right of every screen.
    this.gear = el('button', 'menu-gear', 'Settings');
    this.gear.type = 'button';
    this.gear.setAttribute('aria-label', 'Settings');
    this.gear.prepend(el('span', 'gear-icon', '⚙'));
    this.gear.addEventListener('click', () => this.go('settings'));

    this.card = el('div', 'menu-card');
    this.note = el('div', 'menu-note');
    this.screens.set('home', this.buildHome());
    this.screens.set('solo', this.buildSolo());
    this.screens.set('multi', this.buildMulti());
    this.screens.set('create', this.buildCreate());
    this.screens.set('lobby', this.buildLobby());
    this.screens.set('pause', this.buildPause());
    this.screens.set('settings', this.buildSettings());
    for (const screen of this.screens.values()) this.card.append(screen);
    this.card.append(this.note);

    // Esc on a screen further in goes back a step.
    window.addEventListener('keydown', (e) => {
      if (e.key !== 'Escape' || !this.visible) return;
      // (The Esc that brought the menu up is not also a step back.)
      if (performance.now() - this.shownAt < 250) return;
      const top = this.top;
      if (top !== 'home' && top !== 'pause' && top !== 'lobby' && this.stack.length > 1) this.back();
    });

    // Phones and tablets can load the arena but have nothing to play it with.
    if (window.matchMedia?.('(pointer: coarse)').matches && !window.matchMedia('(any-pointer: fine)').matches) {
      this.setNote('This needs a keyboard and mouse — open it on a desktop or laptop to play.');
    }
    this.root.append(this.gear, this.card);
    parent.append(this.root);
    this.refreshOnlineParts();
    this.render();
  }

  // --- the stack of screens ---------------------------------------------------------------

  private get top(): Screen {
    return this.stack[this.stack.length - 1];
  }

  private go(screen: Screen): void {
    if (this.top === screen) return;
    this.stack.push(screen);
    this.setNote('');
    this.render();
  }

  private back(): void {
    if (this.stack.length > 1) this.stack.pop();
    this.setNote('');
    this.render();
  }

  private reset(stack: Screen[]): void {
    // (Settings open on top of whatever is underneath stay open over the new one.)
    this.stack = this.top === 'settings' && stack[stack.length - 1] !== 'settings' ? [...stack, 'settings'] : [...stack];
    this.render();
  }

  private render(): void {
    const top = this.top;
    for (const [name, screen] of this.screens) screen.classList.toggle('hidden', name !== top);
    this.gear.classList.toggle('hidden', top === 'settings');
    this.card.dataset.screen = top;
    if (top === 'pause') this.showPause();
    if (top === 'multi' || top === 'create') this.refreshOnlineParts();
  }

  /** A screen, with its heading and (further in than the first) a way back. */
  private screen(title: string, back: boolean, sub = ''): [HTMLDivElement, HTMLDivElement] {
    const screen = el('div', 'screen');
    const head = el('div', 'screen-head');
    if (back) {
      const b = el('button', 'back', '← Back');
      b.type = 'button';
      b.addEventListener('click', () => this.back());
      head.append(b);
    }
    const titles = el('div', 'screen-titles');
    titles.append(el('h2', 'screen-title', title));
    if (sub) titles.append(el('div', 'menu-sub', sub));
    head.append(titles);
    screen.append(head);
    return [screen, head];
  }

  // --- home ---------------------------------------------------------------------------------

  private buildHome(): HTMLDivElement {
    const screen = el('div', 'screen home');
    const titles = el('div', 'home-titles');
    titles.append(el('h1', '', 'THE PIT'), el('div', 'menu-sub', SUBTITLE));
    this.loadingLine = el('div', 'loading-line', 'Building arena…');

    const choices = el('div', 'choices');
    const choice = (name: string, about: string, go: Screen): [HTMLButtonElement, HTMLSpanElement] => {
      const b = el('button', 'choice');
      b.type = 'button';
      const text = el('span', 'choice-about', about);
      b.append(el('span', 'choice-name', name), text);
      b.addEventListener('click', () => {
        if (!b.disabled) this.go(go);
      });
      choices.append(b);
      return [b, text];
    };
    [this.soloChoice] = choice('Single player', 'Deathmatch and battle royales against bots.', 'solo');
    [this.multiChoice, this.multiAbout] = choice('Multiplayer', 'Join a game, or make one for your friends.', 'multi');
    this.soloChoice.disabled = true;
    this.multiChoice.disabled = true;
    screen.append(titles, choices, this.loadingLine);
    return screen;
  }

  // --- single player ------------------------------------------------------------------------

  private buildSolo(): HTMLDivElement {
    const [screen] = this.screen('Single player', true);

    const modes = el('div', 'modes');
    const showMode = (): void => {
      for (const b of modes.children) b.classList.toggle('on', (b as HTMLElement).dataset.value === this.settings.mode);
    };
    for (const [value, about] of MODES) {
      const b = el('button', 'mode');
      b.type = 'button';
      b.dataset.value = value;
      b.append(el('span', 'mode-name', MODE_NAMES[value]), el('span', 'mode-about', about));
      b.addEventListener('click', () => {
        this.settings.mode = value;
        showMode();
        this.changed();
      });
      // A second click on the one already picked: play it.
      b.addEventListener('dblclick', () => this.playButton.click());
      modes.append(b);
    }
    this.refreshers.push(showMode);
    showMode();

    const skill = el('div', 'segmented');
    const about = el('div', 'field-hint');
    const showSkill = (): void => {
      for (const b of skill.children) b.classList.toggle('on', ((b as HTMLElement).dataset.value === 'hard') === this.settings.hardBots);
      about.textContent = this.settings.hardBots ? BOTS[1][3] : BOTS[0][3];
    };
    for (const [value, name] of [
      ['regular', 'Regular'],
      ['hard', 'Hard'],
    ]) {
      const b = el('button', '', name);
      b.type = 'button';
      b.dataset.value = value;
      b.addEventListener('click', () => {
        this.settings.hardBots = value === 'hard';
        showSkill();
        this.changed();
      });
      skill.append(b);
    }
    this.refreshers.push(showSkill);
    showSkill();

    this.playButton = el('button', 'play', 'Building arena…');
    this.playButton.type = 'button';
    this.playButton.disabled = true;
    this.playButton.addEventListener('click', () => {
      if (this.ready) this.cb.onPlay();
    });

    const form = el('div', 'form');
    form.append(this.field('Mode', modes), this.field('Bot difficulty', skill, about));
    const actions = el('div', 'form-actions');
    actions.append(this.playButton);
    screen.append(form, actions);
    return screen;
  }

  /** A labelled part of a form, with a line of explanation under it if there is one. */
  private field(label: string, control: HTMLElement, hint?: HTMLElement): HTMLDivElement {
    const f = el('div', 'field');
    f.append(el('div', 'field-label', label), control);
    if (hint) f.append(hint);
    return f;
  }

  // --- multiplayer: the games there are -----------------------------------------------------

  private buildMulti(): HTMLDivElement {
    const [screen] = this.screen('Multiplayer', true);

    // What you are called, where other people can see it. Kept, so it is typed once.
    const name = textInput('', NAME_MAX, 'Player');
    name.value = this.settings.name;
    name.setAttribute('aria-label', 'Your name');
    name.addEventListener('input', () => {
      this.settings.name = cleanName(name.value);
      this.changed();
    });
    name.addEventListener('blur', () => (name.value = this.settings.name));
    const nameRow = el('div', 'multi-name');
    nameRow.append(el('span', 'field-label', 'Your name'), name, el('span', 'online-note', 'Shown to other players.'));

    const head = el('div', 'games-head');
    const label = el('div', 'games-label');
    label.append(el('span', 'field-label', 'Games'), el('span', 'online-note', 'Updates by itself'));
    this.newGameButton = el('button', 'ghost accent', '+ Create game');
    this.newGameButton.type = 'button';
    this.newGameButton.addEventListener('click', () => {
      if (!this.newGameButton.disabled) this.go('create');
    });
    head.append(label, this.newGameButton);
    this.fullNote = el('div', 'online-note full-note hidden', 'This server has as many games as it can run. Join one of them.');
    this.gamesBox = el('div', 'games');

    screen.append(nameRow, head, this.fullNote, this.gamesBox);
    this.showGames();
    return screen;
  }

  /** The server's list of games has been fetched (or could not be, with null). */
  setGames(list: GameList | null): void {
    this.games = list;
    this.refreshOnlineParts();
  }

  /** Bring the parts of the multiplayer screens up to date with the list and where things stand. */
  private refreshOnlineParts(): void {
    const idle = this.online === 'idle' && this.ready;
    const full = this.games?.full === true;
    this.newGameButton.disabled = !idle || full;
    this.fullNote.classList.toggle('hidden', !full);
    this.multiChoice.disabled = !this.ready || this.online === 'hidden';
    this.multiAbout.textContent = this.online === 'hidden' ? 'Not available on this server.' : 'Join a game, or make one for your friends.';
    this.refreshCreate();
    this.showGames();
  }

  private showGames(): void {
    const list = this.games;
    const idle = this.online === 'idle' && this.ready;
    // (Only redrawn when something about it has changed, so that it does not flicker under the mouse.)
    const key = JSON.stringify([list, idle]);
    if (key === this.gamesShown) return;
    this.gamesShown = key;
    if (!list) {
      this.gamesBox.replaceChildren(el('div', 'games-empty', 'Looking for games…'));
      return;
    }
    if (list.games.length === 0) {
      this.gamesBox.replaceChildren(el('div', 'games-empty', 'No games yet. Create one, and tell everyone to join it.'));
      return;
    }
    this.gamesBox.replaceChildren(
      ...list.games.map((g) => {
        const row = el('div', 'game-row');
        const main = el('div', 'game-main');
        const bots = g.bots ? (g.hard ? 'hard bots' : 'bots') : 'no bots';
        main.append(el('div', 'game-name', g.name), el('div', 'game-sub', `${MODE_NAMES[g.mode]}  ·  ${bots}  ·  run by ${g.host}`));
        const full = g.n >= g.max;
        const state = el('div', `game-state ${g.playing ? 'playing' : 'lobby'}`, g.playing ? 'Playing' : 'In lobby');
        const join = el('button', 'ghost', full ? 'Full' : 'Join');
        join.type = 'button';
        join.disabled = full || !idle;
        if (g.playing && g.mode !== 'deathmatch') join.title = 'A match is being played: you will be in the next one.';
        join.addEventListener('click', () => {
          if (this.online === 'idle') this.cb.onJoinGame(g);
        });
        row.append(main, el('div', 'game-count', `${g.n}/${g.max}`), state, join);
        return row;
      }),
    );
  }

  // --- multiplayer: making a game -----------------------------------------------------------

  private buildCreate(): HTMLDivElement {
    const [screen] = this.screen('Create a game', true, `Up to ${NET_PLAYERS} players. It shows in everyone's list until the last person leaves.`);
    const form = el('form', 'form');
    form.noValidate = true;
    form.addEventListener('submit', (e) => {
      e.preventDefault();
      this.createButton.click();
    });

    const input = textInput('game-name-input', GAME_NAME_MAX, 'Name your game');
    input.setAttribute('aria-label', 'Name of your game');
    input.addEventListener('blur', () => (input.value = cleanGameName(input.value)));
    this.gameNameInput = input;
    const nameHint = el('div', 'field-hint', 'Left blank, it is named after you.');

    const modes = el('div', 'modes');
    for (const mode of NET_MODES) {
      const b = el('button', 'mode');
      b.type = 'button';
      b.append(el('span', 'mode-name', MODE_NAMES[mode]), el('span', 'mode-about', MODES.find(([m]) => m === mode)?.[1] ?? ''));
      b.addEventListener('click', () => {
        this.hostMode = mode;
        this.refreshCreate();
      });
      this.createRefreshers.push(() => b.classList.toggle('on', this.hostMode === mode));
      modes.append(b);
    }

    const bots = el('div', 'segmented');
    this.botsAbout = el('div', 'field-hint');
    for (const [name, on, hard] of BOTS) {
      const b = el('button', '', name);
      b.type = 'button';
      b.addEventListener('click', () => {
        this.hostBots = on;
        this.hostHard = hard;
        this.refreshCreate();
      });
      this.createRefreshers.push(() => b.classList.toggle('on', this.hostBots === on && (!on || this.hostHard === hard)));
      bots.append(b);
    }

    this.createButton = el('button', 'play', 'Create game');
    this.createButton.type = 'submit';
    this.createButton.addEventListener('click', (e) => {
      e.preventDefault();
      if (this.online !== 'idle' || this.createButton.disabled) return;
      const name = cleanGameName(input.value);
      input.value = name;
      this.cb.onHostGame(name, this.hostMode, this.hostBots, this.hostBots && this.hostHard);
    });
    this.createSummary = el('div', 'field-hint create-summary');

    form.append(this.field('Game name', input, nameHint), this.field('Mode', modes), this.field('Bots', bots, this.botsAbout));
    const actions = el('div', 'form-actions');
    actions.append(this.createSummary, this.createButton);
    form.append(actions);
    screen.append(form);
    return screen;
  }

  /** Show which kind of game and which bots are picked, and whether a game can be made just now. */
  private refreshCreate(): void {
    if (!this.createButton) return;
    this.createRefreshers.forEach((f) => f());
    const idle = this.online === 'idle' && this.ready;
    const full = this.games?.full === true;
    this.createButton.disabled = !idle || full;
    this.gameNameInput.disabled = !idle;
    this.botsAbout.textContent = BOTS.find(([, on, hard]) => on === this.hostBots && (!on || hard === this.hostHard))?.[3] ?? '';
    const start =
      this.hostMode === 'deathmatch'
        ? 'Under way as soon as it is made: people join and leave at any time.'
        : this.hostBots
          ? 'You start the match from the lobby when everyone is in.'
          : 'Needs two or more people; you start the match from the lobby.';
    this.createSummary.textContent = full ? 'This server has as many games as it can run.' : start;
  }

  // --- multiplayer: the lobby ---------------------------------------------------------------

  private buildLobby(): HTMLDivElement {
    const [screen] = this.screen('Lobby', false);
    this.lobbyBox = el('div', 'online-status');
    screen.append(this.lobbyBox);
    return screen;
  }

  /**
   * Say where things stand with playing online: not offered, on offer, joining a game, in its lobby,
   * or playing in it. `game` is the name of the game; `lobby`, what its lobby last said.
   */
  setOnline(state: OnlineState, game?: string, lobby?: Extract<ServerMsg, { t: 'wait' }>): void {
    const was = this.online;
    this.online = state;
    if (game !== undefined) this.gameLabel = game;
    if (lobby) this.lobby = lobby;
    if (state === 'idle' || state === 'hidden') {
      this.gameLabel = '';
      this.lobby = null;
    }
    const busy = (s: OnlineState): boolean => s === 'connecting' || s === 'waiting' || s === 'playing';
    // Back from a game: the menu opens on the list of games, until something else is played.
    if (state === 'idle' && busy(was)) this.landing = ['home', 'multi'];
    this.refreshOnlineParts();
    this.showLobby();
    if ((state === 'connecting' || state === 'waiting') && this.visible) this.reset(['lobby']);
    if (this.top === 'pause') this.showPause();
  }

  /** What is going on in the lobby, and what there is to do about it. */
  private showLobby(): void {
    const status = this.lobbyBox;
    const state = this.online;
    status.className = `online-status ${state}`;
    const w = state === 'waiting' ? this.lobby : null;
    const game = w?.game || this.gameLabel || 'a game';
    const text = el('div', 'online-status-text');
    let title: string;
    let sub: string;
    if (state === 'connecting') {
      title = `Joining ${game}`;
      sub = 'Connecting…';
    } else if (state === 'playing') {
      title = game;
      sub = 'The match is under way';
    } else if (!w) {
      title = game;
      sub = 'Waiting…';
    } else {
      title = game;
      const bots = w.hard === undefined ? 'no bots' : w.hard ? 'hard bots' : 'bots';
      const people = w.max ? `${w.n}/${w.max} players` : `${w.n} ${w.n === 1 ? 'player' : 'players'}`;
      const short = w.need - w.n;
      let what: string;
      if (w.busy) what = 'A match is being played  ·  you are in the next one';
      else if (w.in !== undefined) what = `Starting in ${w.in}…`;
      else if (w.host) what = short > 0 ? `Waiting for ${short} more to join` : 'Start the match when everyone is in';
      else if (w.names?.length) what = `Waiting for ${w.names[0]} to start the match…`;
      else what = short > 0 ? `Waiting for ${short} more…` : 'Waiting…';
      sub = `${MODE_NAMES[w.mode]}  ·  ${bots}  ·  ${people}  ·  ${what}`;
    }
    text.append(el('div', 'online-status-title', title), el('div', 'online-status-sub', sub));
    // Who is in the lobby, whoever runs it first.
    if (w?.names?.length) {
      const names = el('div', 'online-names');
      w.names.forEach((name, i) => names.append(el('span', i === 0 ? 'online-name host' : 'online-name', name)));
      text.append(names);
    }
    const buttons = el('div', 'online-status-buttons');
    if (w?.host && !w.busy && w.in === undefined) {
      const start = el('button', 'play start', 'Start match');
      start.type = 'button';
      start.disabled = w.n < w.need;
      start.addEventListener('click', () => {
        start.disabled = true;
        this.cb.onBeginOnline();
      });
      buttons.append(start);
    }
    const out = el('button', 'ghost', state === 'connecting' ? 'Cancel' : 'Leave');
    out.type = 'button';
    out.addEventListener('click', () => this.cb.onLeaveOnline());
    buttons.append(out);
    status.replaceChildren(text, buttons);
  }

  // --- in a match: the pause menu -----------------------------------------------------------

  private buildPause(): HTMLDivElement {
    const screen = el('div', 'screen pause');
    this.pauseKicker = el('div', 'pause-kicker');
    this.pauseTitle = el('h1', 'pause-title');
    this.pauseSub = el('div', 'menu-sub');
    this.pauseStack = el('div', 'stack');
    screen.append(this.pauseKicker, this.pauseTitle, this.pauseSub, this.pauseStack);
    return screen;
  }

  /** The pause menu for the match behind it: what it is, and what can be done about it. */
  private showPause(): void {
    const mode = this.sessionMode ?? this.settings.mode;
    const net = this.online === 'playing';
    const over = this.sessionOver;
    this.pauseKicker.textContent = over ? 'Match over' : net ? 'Online  ·  the match goes on' : 'Paused';
    this.pauseTitle.textContent = MODE_NAMES[mode];
    this.pauseSub.textContent = net ? `Multiplayer  ·  ${this.gameLabel || 'online game'}` : `Single player  ·  ${this.settings.hardBots ? 'hard bots' : 'regular bots'}`;

    const items: [string, string, () => void][] = [];
    if (over) items.push([net ? 'Play again' : 'New match', 'play', () => this.cb.onNewMatch()]);
    else items.push(['Resume', 'play', () => this.cb.onPlay()]);
    if (!net && !over) items.push(['Restart', '', () => this.cb.onNewMatch()]);
    items.push(['Settings', '', () => this.go('settings')]);
    items.push([
      net ? 'Leave game' : 'Leave match',
      'danger',
      () => {
        if (net) {
          this.cb.onLeaveOnline();
          return;
        }
        // Back to the single-player choices.
        this.landing = ['home', 'solo'];
        this.cb.onLeave();
      },
    ]);
    this.pauseStack.replaceChildren(
      ...items.map(([label, kind, act]) => {
        const b = el('button', `stack-item ${kind}`, label);
        b.type = 'button';
        b.addEventListener('click', act);
        return b;
      }),
    );
  }

  // --- settings -----------------------------------------------------------------------------

  private buildSettings(): HTMLDivElement {
    const [screen] = this.screen('Settings', true);
    const form = el('div', 'settings');
    const s = this.settings;
    const numeric = (label: string, key: keyof typeof SETTING_RANGE, format: (v: number) => string): void => {
      const [min, max, step] = SETTING_RANGE[key];
      this.slider(form, label, () => s[key], (v) => (s[key] = v), min, max, step, format);
    };
    const percent = (v: number): string => `${Math.round(v * 100)}%`;
    numeric('Mouse sensitivity', 'sensitivity', (v) => v.toFixed(2));
    this.toggle(form, 'Invert mouse Y', 'invertY');
    numeric('Field of view', 'fov', (v) => `${v}`);
    numeric('Volume', 'volume', percent);
    numeric('Crosshair size', 'crosshairSize', (v) => v.toFixed(1));
    this.choice(form, 'Crosshair', 'crosshairStyle', [
      ['cross', 'Cross'],
      ['dot', 'Dot'],
      ['circle', 'Circle'],
    ]);
    this.color(form, 'Crosshair colour', 'crosshairColor');
    const graphics = el('div', 'settings');
    this.sliderFor(graphics, 'Resolution', 'renderScale', percent);
    this.toggle(graphics, 'Auto resolution (hold frame rate)', 'autoScale');
    this.toggle(graphics, 'Smooth edges (reloads)', 'antialias');
    this.toggle(graphics, 'Low-latency display (reloads)', 'lowLatency');
    this.toggle(graphics, 'Show FPS', 'showFps');

    const table = el('div', 'controls');
    for (const [key, what] of CONTROLS) table.append(el('span', 'key', key), el('span', '', what));

    const buttons = el('div', 'menu-buttons');
    const defaults = el('button', 'ghost', 'Default settings');
    defaults.type = 'button';
    defaults.addEventListener('click', () => {
      // Which game to play, and what you are called, are not settings in this sense.
      const { antialias, lowLatency, mode, hardBots, name } = this.settings;
      Object.assign(this.settings, DEFAULT_SETTINGS, { mode, hardBots, name });
      this.refresh();
      this.changed();
      if (this.settings.antialias !== antialias || this.settings.lowLatency !== lowLatency) this.cb.onRestart();
    });
    buttons.append(defaults);
    if (document.fullscreenEnabled) {
      const full = el('button', 'ghost', 'Fullscreen');
      full.type = 'button';
      full.addEventListener('click', () => {
        if (document.fullscreenElement) void document.exitFullscreen();
        else void document.documentElement.requestFullscreen().catch(() => this.setNote('Fullscreen is not available here.'));
      });
      buttons.append(full);
    }

    const columns = el('div', 'menu-columns');
    const left = el('div', 'menu-col');
    left.append(el('div', 'field-label', 'Mouse and sound'), form, el('div', 'field-label', 'Graphics'), graphics);
    const right = el('div', 'menu-col');
    right.append(el('div', 'field-label', 'Controls'), table);
    columns.append(left, right);
    screen.append(columns, buttons);
    return screen;
  }

  private sliderFor(form: HTMLElement, label: string, key: keyof typeof SETTING_RANGE, format: (v: number) => string): void {
    const [min, max, step] = SETTING_RANGE[key];
    this.slider(form, label, () => this.settings[key], (v) => (this.settings[key] = v), min, max, step, format);
  }

  private changed(): void {
    saveSettings(this.settings);
    this.cb.onChange();
  }

  /** A labelled row in a settings form. */
  private row(form: HTMLElement, label: string): HTMLDivElement {
    const row = el('label', 'setting');
    row.append(el('span', 'setting-label', label));
    const control = el('div', 'setting-control');
    row.append(control);
    form.append(row);
    return control;
  }

  private refresh(): void {
    this.refreshers.forEach((f) => f());
  }

  private slider(
    form: HTMLElement,
    label: string,
    get: () => number,
    set: (v: number) => void,
    min: number,
    max: number,
    step: number,
    format: (v: number) => string,
  ): void {
    const control = this.row(form, label);
    const input = el('input');
    input.type = 'range';
    input.min = String(min);
    input.max = String(max);
    input.step = String(step);
    const value = el('span', 'setting-value');
    const refresh = (): void => {
      input.value = String(get());
      value.textContent = format(get());
    };
    input.addEventListener('input', () => {
      set(Number(input.value));
      value.textContent = format(get());
      this.changed();
    });
    control.append(input, value);
    this.refreshers.push(refresh);
    refresh();
  }

  private toggle(form: HTMLElement, label: string, key: 'invertY' | 'showFps' | 'autoScale' | 'antialias' | 'lowLatency'): void {
    const control = this.row(form, label);
    const input = el('input');
    input.type = 'checkbox';
    const refresh = (): void => {
      input.checked = this.settings[key];
    };
    input.addEventListener('change', () => {
      this.settings[key] = input.checked;
      this.changed();
      // The canvas is created with or without smoothing, once.
      if (key === 'antialias' || key === 'lowLatency') this.cb.onRestart();
    });
    control.append(input);
    this.refreshers.push(refresh);
    refresh();
  }

  private choice(form: HTMLElement, label: string, key: 'crosshairStyle', options: [CrosshairStyle, string][]): void {
    const control = this.row(form, label);
    const group = el('div', 'segmented');
    const buttons: HTMLButtonElement[] = [];
    const refresh = (): void => {
      buttons.forEach((b) => b.classList.toggle('on', b.dataset.value === this.settings[key]));
    };
    for (const [value, text] of options) {
      const b = el('button', '', text);
      b.type = 'button';
      b.dataset.value = value;
      b.addEventListener('click', (e) => {
        e.preventDefault();
        this.settings[key] = value;
        refresh();
        this.changed();
      });
      buttons.push(b);
      group.append(b);
    }
    control.append(group);
    this.refreshers.push(refresh);
    refresh();
  }

  private color(form: HTMLElement, label: string, key: 'crosshairColor'): void {
    const control = this.row(form, label);
    const input = el('input');
    input.type = 'color';
    const refresh = (): void => {
      input.value = this.settings[key];
    };
    input.addEventListener('input', () => {
      this.settings[key] = input.value;
      this.changed();
    });
    control.append(input);
    this.refreshers.push(refresh);
    refresh();
  }

  // --- what the game tells the menu ---------------------------------------------------------

  /** Loading progress 0..1, or null once the arena is ready. */
  setLoading(fraction: number | null): void {
    if (fraction === null) {
      this.ready = true;
      this.loadingLine.classList.add('hidden');
      this.soloChoice.disabled = false;
      this.playButton.disabled = false;
      this.playButton.textContent = 'Play';
      this.refreshOnlineParts();
    } else {
      const text = `Building arena… ${Math.round(fraction * 100)}%`;
      this.loadingLine.textContent = text;
      this.playButton.textContent = text;
    }
  }

  setNote(text: string): void {
    this.note.textContent = text;
    this.note.classList.toggle('show', text.length > 0);
  }

  /**
   * Put the menu up. `paused` with the mode of the match under way behind it (and whether that match
   * is finished) for the pause menu; otherwise the menu for choosing what to play.
   */
  show(paused: boolean, sessionMode: GameMode | null = null, sessionOver = false): void {
    this.sessionMode = sessionMode;
    this.sessionOver = sessionOver;
    if (this.online === 'connecting' || this.online === 'waiting') this.reset(['lobby']);
    else if (paused) this.reset(['pause']);
    else this.reset(this.landing);
    this.shownAt = performance.now();
    this.root.classList.remove('hidden');
  }

  hide(): void {
    this.root.classList.add('hidden');
    // Off to play single player: the menu after it opens where that was chosen from.
    if (this.top === 'solo') this.landing = ['home', 'solo'];
  }

  get visible(): boolean {
    return !this.root.classList.contains('hidden');
  }
}
