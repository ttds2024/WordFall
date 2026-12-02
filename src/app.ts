import { setupAuth } from './auth/ui';
import { setupBoard } from './backend/board-ui';
import { submitRound } from './backend/client';
import { defaultName, loadGuest, saveGuest } from './backend/guest';
import { setupMatch } from './backend/match-ui';
import { BotController } from './application/bot-controller';
import { SettingsDialogController } from './application/settings-dialog-controller';
import { OnlineLobbyController } from './application/online-lobby-controller';
import { GameHud, type DictionaryState, wordStatusKey } from './presentation/game-hud';
import { ResultDialog } from './presentation/result-dialog';
import { getAppElements } from './presentation/app-elements';
import { GameKeyboardController } from './application/game-keyboard-controller';
import { DictionaryLoader } from './application/dictionary-loader';
import { OnlineGameMessageController } from './application/online-game-message-controller';
import { Dictionary } from './core/dictionary';
import { type RoundKind } from './core/round';
import { RoundController } from './application/round-controller';
import { RoundLifecycleController } from './application/round-lifecycle-controller';
import { GameFieldController } from './application/game-field-controller';
import { MatchController } from './application/match-controller';
import { MatchResultController } from './application/match-result-controller';
import { wordMultiplier } from './core/scoring';
import { JOKER } from './core/word';
import { WordTracker } from './core/word-tracker';
import { WordSubmissionController } from './application/word-submission-controller';
import { Game } from './game/game';
import type { ServerMessage } from './net/protocol';
import { bumpScore, floatPosition, pointsText, showScoreFloat } from './score-float';
import type { Tile } from './game/physics';
import { loadSettings, type Settings } from './settings';
import { Sounds } from './sound';
import { t, type Language } from './i18n';

const TOAST_MS = 1400;
/** A joker from the player's stock in the word being built; it is not a tile on the field. */
const HAND_JOKER = { letter: JOKER, kind: 'joker' } as const;
type WordItem = Tile | typeof HAND_JOKER;
const MAX_JOKERS = 3;

function isTile(item: WordItem): item is Tile {
  return item !== HAND_JOKER;
}

async function fetchDictionary(lang: Language): Promise<Dictionary | undefined> {
  if (!__DICTIONARIES__.includes(lang)) return undefined;
  const response = await fetch(`dict/${lang}.txt`);
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  return Dictionary.fromText(await response.text());
}

/** Wires the start menu, game field, word bar, score, timer, buttons and settings dialog. */
export function startApp(defaultLanguage: Language): void {
  const storage = (() => {
    try {
      return window.localStorage;
    } catch {
      return undefined;
    }
  })();
  const settings: Settings = loadSettings(
    { lang: defaultLanguage, sound: true, theme: 'halloween' },
    storage,
  );

  const ui = getAppElements();
  const resultDialog = new ResultDialog(ui.resultDialog);

  const hud = new GameHud({
    word: ui.word,
    multiplier: ui.multiplier,
    status: ui.status,
    jokerCount: ui.jokerCount,
    jokerButton: ui.jokerButton,
    vsYouScore: ui.vsYouScore,
    vsBotScore: ui.vsBotScore,
    vsSeconds: ui.vsSeconds,
    vsRing: ui.vsRing,
    vsRingFill: ui.vsRingFill,
    menuButton: ui.menuButton,
    menuClose: ui.menuClose,
    onlineCode: ui.onlineCode,
    langRu: ui.langRu,
  });
  const tracker = new WordTracker<WordItem>(undefined);
  const sounds = new Sounds();
  sounds.enabled = settings.sound;
  const auth = setupAuth(() => settings.lang);
  // Online the player is a guest, known by a secret token this browser keeps.
  const guest = loadGuest(storage, () =>
    defaultName(t(settings.lang, 'guest')),
  );
  setupBoard(
    () => settings.lang,
    () => guest,
    (name) => {
      guest.name = name;
      saveGuest(storage, guest);
    },
  );
  let dictionaryState: DictionaryState = 'loading';
  /** Stars collected this round and not spent yet (one may be in the word being built). */
  let jokers = 0;
  let toastTimer = 0;
  const roundController = new RoundController();
  /** The finished round the result window is showing. */
  let result: { kind: RoundKind; timeUp: boolean; title?: string } | undefined;
  let dictionary: Dictionary | undefined;
  // The other side's score: the bot's, or the friend's in a match.
  let rivalScore = 0;
  let onlineRivalName = '';
  const matchResultController = new MatchResultController();
  const matchController = new MatchController({
    isRoundActive: () => Boolean(roundController.round),
    onScore(points) {
      rivalScore = points;
      renderResult();
    },
    onLeft() {
      if (roundController.round) {
        showToast(t(settings.lang, 'friendLeft'), 'bad');
      }
    },
    onSettled() {
      renderResult();
    },
  });
  /** Holds the field back until a match's round starts, at the same moment for both players. */
  const matchUi = setupMatch({
    language: () => settings.lang,
    name: () => guest.name,
    start(started, opponentName, start) {
      matchController.attach(
        started,
        opponentName || t(settings.lang, 'friend'),
      );
      startRound('match', start);
    },
    // Once the friend's round is over their score stands.
    score(points) {
      matchController.receiveScore(points);
    },
    final(points) {
      matchController.receiveFinal(points);
    },
    left() {
      matchController.receiveLeft();
    },
  });
  // Online on a shared field: the other player's name and the picks last shown to the other player.
  let sentPicks = '';

  const online = new OnlineLobbyController({
    elements: {
      dialog: ui.online,
      choose: ui.onlineChoose,
      code: ui.onlineCode,
      status: ui.onlineStatus,
      room: ui.onlineRoom,
    },
    language: () => settings.lang,
    playerName: () => auth.name() ?? t(settings.lang, 'player'),
    onMessage: handleServer,
    onDisconnected() {
      if (roundController.round?.kind === 'pvp') {
        endRound(t(settings.lang, 'connectionLost'));
      }
      else online.showLobby(t(settings.lang, 'offline'));
    },
  });

  const onlineMessages = new OnlineGameMessageController({
    waiting: () => online.showLobby(t(settings.lang, 'searching'), false),
    room: (code) => online.showLobby(t(settings.lang, 'roomOpen'), false, code),
    error: (reason) => {
      leaveServer();
      online.showLobby(
        t(
          settings.lang,
          reason === 'noRoom'
            ? 'noRoom'
            : reason === 'language'
              ? 'roomLanguage'
              : 'offline',
        ),
      );
    },
    start: (message) => {
      onlineRivalName = message.opponent || t(settings.lang, 'opponent');
      if (ui.online.open) ui.online.close('started');
      resultDialog.close();
      startRound('pvp', { seed: message.seed, delay: 0 });
      jokers = message.stars;
      render();
    },
    pick: (tiles) => {
      const picked = new Set(tiles);
      for (const tile of game.tiles()) tile.bot = picked.has(tile.seq);
    },
    star: (message) => {
      jokers = message.stars;
      game.removeTiles(game.tilesBySeq([message.tile]));
      if (message.by === 'you') {
        sounds.play('clicked');
        bumpScore(ui.jokerButton);
      }
      render();
    },
    hat: (tiles) => {
      game.changeLetters(tiles);
      render();
    },
    claimed: onClaimed,
    rejected: (message) => {
      if (
        message.id !== undefined &&
        !wordSubmission.handleRejected(message.id)
      ) {
        return;
      }
      showToast(
        t(
          settings.lang,
          message.reason === 'taken'
            ? 'tooSlow'
            : message.reason === 'used'
              ? 'statusUsed'
              : message.reason === 'full'
                ? 'jokersFull'
                : 'statusUnknown',
        ),
        'bad',
      );
      render();
    },
    end: (message) => {
      wordSubmission.setAuthoritativeScore(message.you);
      rivalScore = message.opponent;
      const key =
        message.reason === 'left'
          ? 'opponentLeft'
          : wordSubmission.score > rivalScore
            ? 'youWin'
            : wordSubmission.score < rivalScore
              ? 'opponentWins'
              : 'draw';
      leaveServer();
      endRound(t(settings.lang, key));
    },
  });

  const wordSubmission = new WordSubmissionController(tracker, {
    isOnline: () => roundController.round?.kind === 'pvp',
    sendClaim: (claim) => online.send({ type: 'word', ...claim }),
    tileSequence: (item) => (isTile(item) ? item.seq : undefined),
  });

  const fieldController = new GameFieldController({
    roundKind: () => roundController.round?.kind,
    hasPendingWord: () => wordSubmission.pending !== undefined,
    isInWord: (tile) => tracker.includes(tile),
    addToWord: (tile) => tracker.add(tile),
    removeFromWord: (tiles) => tracker.remove(tiles),
    removeFromField: (tile) => game.removeTiles([tile]),
    submitWord,
    clearWord,
    explode: (tile) => game.explode(tile),
    collectJoker,
    playClick: () => sounds.play('clicked'),
    render,
    invalidateBot: (changed) => botController?.invalidate(changed),
    sendSpell: (hat, changed) =>
      online.send({
        type: 'hat',
        hat,
        tiles: changed.map((tile) => tile.seq),
      }),
    advanceRound: (elapsed) => roundController.advance(elapsed),
    updateBot: (elapsed) => botController?.update(elapsed),
    endRound: () => endRound(),
  });
  const game = new Game(ui.field, settings.lang, fieldController);

  const botController = new BotController(
    game,
    () => dictionary,
    {
      isUsed: (word) => tracker.isUsed(word),
      markUsed: (word) => tracker.markUsed(word),
      removeFromWord: (tiles) => tracker.remove(tiles),
    },
    {
      onScore(tiles, word, points) {
        const at = floatPosition(
          tiles.map((tile) => tile.body.position),
          ui.fieldWrap.clientWidth,
          ui.fieldWrap.clientHeight,
        );
        rivalScore += points;
        showScoreFloat(
          ui.fieldWrap,
          at,
          `🤖 ${pointsText(points)}`,
          word,
          'bot',
        );
        bumpScore(ui.vsBotScore);
      },
      onMiss(tiles, word) {
        const at = floatPosition(
          tiles.map((tile) => tile.body.position),
          ui.fieldWrap.clientWidth,
          ui.fieldWrap.clientHeight,
        );
        showScoreFloat(
          ui.fieldWrap,
          at,
          t(settings.lang, 'botMissed'),
          word,
          'bot',
        );
      },
    },
  );

  /** Whether the other side of a round of this kind is a person, shown by name and initial. */
  function versusPlayer(kind: RoundKind): boolean {
    return kind === 'match' || kind === 'pvp';
  }

  const roundLifecycle = new RoundLifecycleController({
    rounds: roundController,
    game,
    bot: botController,
    words: wordSubmission,
    match: {
      active: () => matchController.active,
      resetRound: () => matchController.resetRound(),
      finishLocal: (score) => matchController.finishLocal(score),
      close: (leaving) => closeMatch(leaving),
    },
    language: () => settings.lang,
    opponentName: (kind) =>
      kind === 'match' ? matchController.opponentName : onlineRivalName,
    setMode(kind, opponentName) {
      document.getElementById('app')!.dataset.mode = kind;
      ui.vsBotLabel.textContent = versusPlayer(kind)
        ? opponentName
        : t(settings.lang, 'bot');
      ui.vsRivalInitial.textContent = opponentName.charAt(0).toUpperCase();
      ui.vsAvatar.textContent = (auth.name() ?? t(settings.lang, 'you'))
        .charAt(0)
        .toUpperCase();
      sentPicks = '';
    },
    leaveServer,
    clearWord,
    menuCloseVisible: () => !ui.menuClose.hidden,
    setMenu(visible, closeVisible) {
      ui.menuClose.hidden = !closeVisible;
      ui.menu.hidden = !visible;
    },
    hideMenu() {
      ui.menuClose.hidden = true;
      ui.menu.hidden = true;
    },
    hideMenuClose: () => { ui.menuClose.hidden = true; },
    setJokers: (count) => { jokers = count; },
    resetRivalScore: () => { rivalScore = 0; },
    onFinished(finished, title) {
      result = { kind: finished.kind, timeUp: finished.timeUp, title };
      renderResult();
    },
    showResult: () => resultDialog.show(),
    reportRound(report) {
      submitRound(guest, report).catch(() => {});
    },
    reportContext: () => ({
      words: [...wordSubmission.foundWords],
      botScore: rivalScore,
    }),
  });

  function startRound(
    kind: RoundKind,
    start?: { seed: number; delay: number },
  ): void {
    roundLifecycle.start(kind, start);
  }

  function checkMatchClock(): void {
    roundLifecycle.checkMatchClock();
  }

  function pauseRound(): void {
    roundLifecycle.pause();
  }

  function resumeRound(): void {
    roundLifecycle.resume();
  }

  function dropRound(): void {
    roundLifecycle.drop();
  }

  function endRound(title?: string): void {
    roundLifecycle.end(title);
  }

  /**
   * The result window's words: against the bot or a friend, who won (or that the friend is still
   * playing, or left); otherwise whether time ran out. A friend's score can still change.
   */
  function renderResult(): void {
    if (!result) return;
    const lang = settings.lang;
    const view = matchResultController.build({
      kind: result.kind,
      timeUp: result.timeUp,
      title: result.title,
      playerScore: wordSubmission.score,
      rivalScore,
      rivalCompletion:
        result.kind === 'match' ? matchController.rivalDone : undefined,
    });
    const opponentName =
      result.kind === 'match' ? matchController.opponentName : onlineRivalName;
    resultDialog.render(
      view,
      {
        opponent: opponentName,
        bot: t(lang, 'bot'),
      },
      (key) => t(lang, key),
    );
  }

  /** Hangs up the match, telling the friend if we are walking out on it. */
  function closeMatch(leaving: boolean): void {
    matchController.close(leaving);
  }

  /** Closing the result: "Play again" starts the same kind of round; otherwise the menu stays. */
  function closeResult(): void {
    const again = resultDialog.returnValue === 'again';
    resultDialog.returnValue = '';
    // Closed while still waiting for the friend's final score: the match is over for us.
    closeMatch(true);
    result = undefined;
    roundController.clearFinished();
    if (!again) return;
    // A new match needs a new code; any other round just starts again.
    if (roundController.lastKind === 'match') matchUi.open();
    else if (roundController.lastKind === 'pvp') openOnline();
    else startRound(roundController.lastKind);
  }

  /** A tapped star leaves the field and joins the player's stock; with a full stock it stays. */
  function collectJoker(tile: Tile): void {
    if (jokers >= MAX_JOKERS) {
      showToast(t(settings.lang, 'jokersFull'), 'bad');
      return;
    }
    // Online the server hands out stars, so both players cannot take the same one.
    if (roundController.round?.kind === 'pvp') {
      online.send({ type: 'star', tile: tile.seq });
      return;
    }
    game.removeTiles([tile]);
    jokers++;
    sounds.play('clicked');
    bumpScore(ui.jokerButton);
    render();
  }

  /** The joker button (or *): puts a star from the stock into the word, at most one per word. */
  function useJoker(): void {
    if (!roundController.round || !ui.menu.hidden) return;
    if (tracker.includes(HAND_JOKER)) {
      showToast(t(settings.lang, 'oneJoker'), 'bad');
      return;
    }
    if (jokers === 0) {
      showToast(t(settings.lang, 'noJokers'), 'bad');
      return;
    }
    tracker.add(HAND_JOKER);
    sounds.play('clicked');
    render();
  }

  function clearWord(): void {
    for (const item of tracker.items) if (isTile(item)) item.selected = false;
    tracker.clear();
    render();
  }

  function submitWord(): void {
    const outcome = wordSubmission.submit();
    if (outcome.type === 'ignored' || outcome.type === 'claim') return;
    if (outcome.type === 'invalid') {
      showToast(t(settings.lang, wordStatusKey(outcome.reason)), 'bad');
      return;
    }

    matchController.sendScore(outcome.score);
    if (outcome.items.includes(HAND_JOKER)) jokers--;
    const tiles = outcome.items.filter(isTile);
    const at = floatPosition(
      tiles.map((tile) => tile.body.position),
      ui.fieldWrap.clientWidth,
      ui.fieldWrap.clientHeight,
    );
    game.removeTiles(tiles);
    showScoreFloat(ui.fieldWrap, at, pointsText(outcome.points), outcome.word);
    sounds.play('success');
    bumpScore(ui.vsYouScore);
    render();
  }

  /** Online: tells the other player which tiles are in the word being built, when they change. */
  function sendPicks(): void {
    if (roundController.round?.kind !== 'pvp') return;
    const tiles = tracker.items.filter(isTile).map((tile) => tile.seq);
    const key = tiles.join(',');
    if (key === sentPicks) return;
    sentPicks = key;
    online.send({ type: 'pick', tiles });
  }

  /** "Play vs player": the window to find a match or share a room. */
  function openOnline(): void {
    online.open();
  }

  /** Closes the connection; the server counts it as leaving the match. */
  function leaveServer(): void {
    online.leave();
    wordSubmission.cancelPending();
  }

  function handleServer(message: ServerMessage): void {
    onlineMessages.handle(message);
  }

  /** A word scored online, by either player: its tiles leave both fields. */
  function onClaimed(message: Extract<ServerMessage, { type: 'claimed' }>): void {
    const resolution = wordSubmission.handleClaimed(message);
    const tiles = game.tilesBySeq(message.tiles);
    const at = floatPosition(
      tiles.map((tile) => tile.body.position),
      ui.fieldWrap.clientWidth,
      ui.fieldWrap.clientHeight,
    );
    rivalScore = message.opponent;
    jokers = message.stars;
    const word = message.word.toUpperCase();
    if (message.by === 'you') {
      for (const item of resolution.items) {
        if (isTile(item)) item.selected = false;
      }
      showScoreFloat(ui.fieldWrap, at, pointsText(message.points), word);
      sounds.play('success');
      bumpScore(ui.vsYouScore);
    } else {
      // Their letters leave the word being built here (a ghost in it has left the field already).
      for (const tile of tiles) tile.selected = false;
      // The controller has removed these tiles from the word being built.
      showScoreFloat(
        ui.fieldWrap,
        at,
        `${onlineRivalName} ${pointsText(message.points)}`,
        word,
        'bot',
      );
      bumpScore(ui.vsBotScore);
    }
    game.removeTiles(tiles);
    render();
  }

  function showToast(text: string, kind: 'good' | 'bad'): void {
    ui.toast.textContent = text;
    ui.toast.className = `toast show ${kind}`;
    clearTimeout(toastTimer);
    toastTimer = window.setTimeout(
      () => (ui.toast.className = 'toast'),
      TOAST_MS,
    );
  }

  function render(): void {
    const status = tracker.status();
    const remaining = roundController.round?.remaining;
    hud.renderWord({
      word: tracker.word,
      multiplier: wordMultiplier(tracker.items),
      status,
      dictionaryState,
      lang: settings.lang,
      resolved: tracker.resolved,
    });
    if (remaining !== undefined) {
      hud.renderBar(
        remaining,
        wordSubmission.score,
        rivalScore,
        settings.theme,
        settings.lang,
      );
    }
    hud.renderJokers(jokers, tracker.includes(HAND_JOKER), settings.lang);
    sendPicks();
  }

  function translate(): void {
    hud.translate(settings.lang, () => auth.render());
  }

  const dictionaryLoader = new DictionaryLoader(fetchDictionary);

  async function loadWords(): Promise<void> {
    await dictionaryLoader.load(settings.lang, (state, loaded) => {
      dictionaryState = state;
      dictionary = loaded;
      tracker.setDictionary(loaded);
      render();
    });
  }

  const settingsDialog = new SettingsDialogController({
    dialog: ui.dialog,
    settings,
    sounds,
    storage,
    applyTheme,
    onLanguageChange(lang) {
      // New letters and words: a paused round cannot go on.
      dropRound();
      game.reset(lang);
      translate();
      void loadWords();
    },
  });

  ui.menuSettings.addEventListener('click', settingsDialog.open);
  ui.menuButton.addEventListener('click', pauseRound);
  ui.jokerButton.addEventListener('click', useJoker);
  ui.menuClose.addEventListener('click', resumeRound);
  ui.playTimed.addEventListener('click', () => startRound('solo'));
  ui.playBot.addEventListener('click', () => startRound('bot'));
  ui.playOnline.hidden = !online.available;
  ui.playOnline.addEventListener('click', openOnline);
  ui.onlineQuick.addEventListener('click', () => online.quickMatch());
  ui.onlineCreate.addEventListener('click', () => online.createRoom());
  ui.onlineJoin.addEventListener('click', () => online.joinRoom());
  ui.onlineCode.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') {
      e.preventDefault();
      online.joinRoom();
    }
  });
  ui.online.addEventListener('close', () => online.closeDialog());
  ui.dialog.addEventListener('close', settingsDialog.apply);
  resultDialog.addEventListener('close', closeResult);
  // Leaving the page leaves the match.
  window.addEventListener('pagehide', () => closeMatch(true));
  window.setInterval(checkMatchClock, 500);
  document.addEventListener('visibilitychange', checkMatchClock);
  new GameKeyboardController({
    hasActiveRound: () => Boolean(roundController.round),
    isMenuVisible: () => !ui.menu.hidden,
    resume: resumeRound,
    submitWord,
    clearWord,
    useJoker,
  }).attach(window, document);

  /** Classic or 8-bit: the page's look (style.css) and the tiles' (the renderer). */
  function applyTheme(): void {
    hud.applyTheme(settings.theme, (theme) => game.setTheme(theme));
  }

  applyTheme();
  translate();
  render();
  void loadWords();
}