import { setupAuth } from './auth/ui';
import { fetchPlayerInventory, setupShop, spendPlayerInventoryItem } from './net/shop';
import { setupLeaderboard } from './presentation/leaderboard-dialog';
import { fetchDailyChallenge, fetchDailyLeaderboard, submitDailyScore } from './net/daily-challenge';
import { fetchLeaderboard } from './net/leaderboard';
import { BotController } from './application/bot-controller';
import { SettingsDialogController } from './application/settings-dialog-controller';
import { OnlineLobbyController } from './application/online-lobby-controller';
import { GameHud, type DictionaryState, wordStatusKey } from './presentation/game-hud';
import { setupGameHudLayout } from './presentation/game-hud-layout';
import { ResultDialog } from './presentation/result-dialog';
import { getAppElements } from './presentation/app-elements';
import { GameKeyboardController } from './application/game-keyboard-controller';
import { DictionaryLoader } from './application/dictionary-loader';
import { OnlineGameMessageController } from './application/online-game-message-controller';
import { Dictionary } from './core/dictionary';
import { type RoundKind } from './core/round';
import { shouldPlayBackgroundMusic } from './audio/music-policy';
import { RoundController } from './application/round-controller';
import {
  RoundLifecycleController,
  type RoundStart,
} from './application/round-lifecycle-controller';
import { GameFieldController } from './application/game-field-controller';
import { RoundResultController } from './application/round-result-controller';
import { wordMultiplier } from './core/scoring';
import { JOKER } from './core/word';
import { WordTracker } from './core/word-tracker';
import { WordSubmissionController } from './application/word-submission-controller';
import { Game } from './game/game';
import type { ServerMessage } from './net/protocol';
import { FLOAT_MS, bumpScore, floatPosition, pointsText, showScoreFloat, showShieldFloat } from './score-float';
import type { Tile } from './game/physics';
import { loadSettings, randomBackgroundImage, saveSettings, type BackgroundImage, type Settings } from './settings';
import { Sounds } from './sound';
import { t, type Language } from './i18n';
import badUrl from './images/bad.png';
import back1Url from './images/back_1.jpg';
import back2Url from './images/back_2.jpg';
import back3Url from './images/back_3.jpg';
import back4Url from './images/back_4.jpg';
import back5Url from './images/back_5.jpg';

const TOAST_MS = 1400;
/** A joker from the player's stock in the word being built; it is not a tile on the field. */
const HAND_JOKER = { letter: JOKER, kind: 'joker' } as const;
type WordItem = Tile | typeof HAND_JOKER;
const MAX_JOKERS = 5;
const GAME_THEME = 'halloween' as const;
const BACKGROUND_IMAGE_URLS: Record<BackgroundImage, string> = {
  back_1: back1Url,
  back_2: back2Url,
  back_3: back3Url,
  back_4: back4Url,
  back_5: back5Url,
};

function applyBackgroundImage(backgroundImage: BackgroundImage): void {
  document.documentElement.style.setProperty(
    '--scene-background-image',
    `url("${BACKGROUND_IMAGE_URLS[backgroundImage]}")`,
  );
}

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
export function startApp(
  defaultLanguage: Language,
  vkPlayerName: () => string | undefined = () => undefined,
  vkPlayerAvatar: () => string | undefined = () => undefined,
): void {
  const storage = (() => {
    try {
      return window.localStorage;
    } catch {
      return undefined;
    }
  })();
  const settings: Settings = loadSettings(
    { lang: defaultLanguage, sound: true },
    storage,
  );
  applyBackgroundImage(randomBackgroundImage());

  const ui = getAppElements();
  const dailyChallengeBest = document.querySelector<HTMLElement>('#daily-challenge-best')!;
  const howToPlayDialog = document.querySelector<HTMLDialogElement>('#how-to-play-dialog')!;
  document.querySelector<HTMLButtonElement>('#how-to-play-button')!.addEventListener('click', () => howToPlayDialog.showModal());
  document.querySelector<HTMLButtonElement>('#how-to-play-close')!.addEventListener('click', () => howToPlayDialog.close());

  ui.badDefuserIcon.src = badUrl;
  setupGameHudLayout();
  const resultDialog = new ResultDialog(ui.resultDialog);

  const hud = new GameHud({
    word: ui.word,
    multiplier: ui.multiplier,
    status: ui.status,
    jokerCount: ui.jokerCount,
    shieldCount: ui.shieldCount,
    shieldCounter: ui.shieldCounter,
    jokerButton: ui.jokerButton,
    scannerButton: ui.scannerButton,
    badDefuserCount: ui.badDefuserCount,
    vsYouScore: ui.vsYouScore,
    vsBotScore: ui.vsBotScore,
    vsSeconds: ui.vsSeconds,
    vsRing: ui.vsRing,
    vsRingFill: ui.vsRingFill,
    menuButton: ui.menuButton,
    menuClose: ui.menuClose,
    onlineCode: ui.onlineCode,
    langRu: ui.langRu,
    menuTitle: ui.menuTitle,
  });
  const tracker = new WordTracker<WordItem>(undefined);
  const sounds = new Sounds();
  sounds.enabled = settings.sound;
  updateSoundButton();
  const auth = setupAuth(() => settings.lang, vkPlayerName, vkPlayerAvatar);
  setupShop({
    button: document.querySelector<HTMLButtonElement>('#open-shop')!,
    dialog: document.querySelector<HTMLDialogElement>('#shop-dialog')!,
    token: auth.accessToken,
    ready: auth.ready,
    language: () => settings.lang,
    onGemsPurchased: () => sounds.play('purchase'),
    onRewardedAdClaimed: () => sounds.play('purchase'),
  });

  let ownedInventory: { joker: number; shield: number } | undefined;
  let inventoryRevision = 0;

  function renderOwnedInventory(): void {
    hud.renderOwnedInventory(ownedInventory?.joker, ownedInventory?.shield);
  }

  async function refreshOwnedInventory(): Promise<void> {
    const revision = inventoryRevision;
    ownedInventory = undefined;
    renderOwnedInventory();
    try {
      await auth.ready();
      const token = auth.accessToken();
      if (!token) return;
      const inventory = await fetchPlayerInventory(token);
      // Do not overwrite a more recent local decrement if a Joker/Shield was used
      // while this inventory request was in flight.
      if (revision !== inventoryRevision) return;
      ownedInventory = inventory;
      renderOwnedInventory();
    } catch (error) {
      console.warn('Could not load player inventory', error);
    }
  }

  /** Persists one consumed item in the authenticated player's provider-scoped inventory. */
  async function persistConsumedInventoryItem(itemKey: 'joker' | 'shield'): Promise<void> {
    try {
      await auth.ready();
      const token = auth.accessToken();
      if (!token) throw new Error('Missing player session token');

      // Reuse the same key for a retry: the server ledger makes an uncertain response safe.
      const idempotencyKey = `round-item:${crypto.randomUUID()}`;
      try {
        await spendPlayerInventoryItem(token, itemKey, idempotencyKey);
      } catch (error) {
        if (error instanceof Error &&
            ['INSUFFICIENT', 'SESSION', 'UNAVAILABLE'].includes(error.message)) throw error;
        await spendPlayerInventoryItem(token, itemKey, idempotencyKey);
      }
      inventoryRevision++;
      if (ownedInventory) {
        ownedInventory = {
          ...ownedInventory,
          [itemKey]: Math.max(0, ownedInventory[itemKey] - 1),
        };
        renderOwnedInventory();
      }
    } catch (error) {
      console.error(`Could not persist ${itemKey} consumption`, error);
      showToast(t(settings.lang, 'inventorySyncFailed'), 'bad');
    }
  }

  const menuPlayerAvatar = document.querySelector<HTMLImageElement>('#menu-player-avatar')!;
  const menuPlayerInitial = document.querySelector<HTMLElement>('#menu-player-initial')!;
  const menuPlayerName = document.querySelector<HTMLElement>('#menu-player-name')!;
  const menuPlayerRating = document.querySelector<HTMLElement>('#menu-player-rating')!;
  const vsPlayerRating = document.querySelector<HTMLElement>('#vs-player-rating')!;
  let currentPvpRating: number | undefined;

  function renderVsPlayerRating(): void {
    const isPvp = roundController.round?.kind === 'pvp';
    vsPlayerRating.hidden = !isPvp;
    if (isPvp) {
      const value = currentPvpRating === undefined ? '—' : String(currentPvpRating);
      const label = t(settings.lang, 'rating') + ': ' + value;
      vsPlayerRating.textContent = label;
      vsPlayerRating.setAttribute('aria-label', label);
    }
  }

  async function refreshPvpPlayerRating(): Promise<void> {
    try {
      const leaderboard = await fetchLeaderboard(settings.lang, auth.accessToken());
      const player = leaderboard.player ?? leaderboard.entries.find((entry) => entry.isYou);
      if (player) currentPvpRating = player.rating;
    } catch {
      // Keep the last known rating visible if the leaderboard service is temporarily unavailable.
    }
    renderVsPlayerRating();
  }

  async function refreshMenuPlayer(): Promise<void> {
    await auth.ready();
    const name = vkPlayerName() ?? auth.name() ?? t(settings.lang, 'player');
    menuPlayerName.textContent = name;
    menuPlayerInitial.textContent = name.trim().charAt(0).toUpperCase() || '?';
    const avatar = vkPlayerAvatar();
    menuPlayerAvatar.onerror = () => {
      menuPlayerAvatar.hidden = true;
      menuPlayerInitial.hidden = false;
    };
    menuPlayerAvatar.hidden = !avatar;
    menuPlayerInitial.hidden = Boolean(avatar);
    if (avatar) menuPlayerAvatar.src = avatar;
    else menuPlayerAvatar.removeAttribute('src');

    menuPlayerRating.textContent = '—';
    try {
      const leaderboard = await fetchLeaderboard(settings.lang, auth.accessToken());
      const player = leaderboard.player ?? leaderboard.entries.find((entry) => entry.isYou);
      if (player) {
        currentPvpRating = player.rating;
        menuPlayerRating.textContent = String(player.rating);
        renderVsPlayerRating();
      }
    } catch {
      // The profile remains available when the rating service is offline or not configured.
    }
  }

  void refreshMenuPlayer();
  const leaderboard = setupLeaderboard(
    () => settings.lang,
    auth.accessToken,
    auth.ready,
  );
  let dictionaryState: DictionaryState = 'loading';
  /** Stars collected this round and not spent yet (one may be in the word being built). */
  let jokers = 0;
  /** Bombs the player can manually defuse this round. */
  let bombDefusers = 5;
  /** One charge protects every selected letter hit by a single bomb blast. */
  let shields = 5;
  let toastTimer = 0;
  const roundController = new RoundController();

  function syncBackgroundMusic(): void {
    if (shouldPlayBackgroundMusic(roundController.round?.kind, !ui.menu.hidden, settings.sound)) {
      sounds.startMusic();
    } else {
      sounds.stopMusic();
    }
  }
  /** The finished round the result window is showing. */
  let result: { kind: RoundKind; timeUp: boolean; title?: string } | undefined;
  let dictionary: Dictionary | undefined;
  // The other side's score: the bot's, or the online opponent's.
  let rivalScore = 0;
  let onlineRivalName = '';
  let onlineRivalAvatar: string | undefined;
  let dailyChallengeDate = '';
  let dailyBestScore: number | null | undefined;
  const roundResultController = new RoundResultController();

  function renderDailyBest(): void {
    dailyChallengeBest.hidden = dailyBestScore == null;
    if (dailyBestScore == null) return;
    dailyChallengeBest.textContent =
      `${t(settings.lang, 'dailyBestLabel')}: ${dailyBestScore.toLocaleString()}`;
  }

  async function refreshDailyChallengeBest(): Promise<void> {
    dailyBestScore = undefined;
    try {
      await auth.ready();
      const challenge = await fetchDailyChallenge(settings.lang);
      const leaderboard = await fetchDailyLeaderboard(challenge.date, settings.lang, auth.accessToken());
      dailyBestScore = leaderboard.player?.score ?? null;
    } catch {
      dailyBestScore = undefined;
    }
    renderDailyBest();
  }
  void refreshDailyChallengeBest();
  // Online on a shared field: the other player's name and the picks last shown to the other player.
  let sentPicks = '';
  let opponentPickSeqs: number[] = [];

  const online = new OnlineLobbyController({
    elements: {
      dialog: ui.online,
      choose: ui.onlineChoose,
      code: ui.onlineCode,
      language: ui.onlineLanguage,
      status: ui.onlineStatus,
      room: ui.onlineRoom,
    },
    uiLanguage: () => settings.lang,
    gameLanguage: () => settings.gameLanguage ?? 'ru',
    playerName: () => vkPlayerName() ?? auth.name() ?? t(settings.lang, 'player'),
    playerAvatar: vkPlayerAvatar,
    accessToken: auth.accessToken,
    identityReady: auth.ready,
    onMessage: handleServer,
    onDisconnected() {
      if (roundController.round?.kind === 'pvp') {
        endRound(t(settings.lang, 'connectionLost'));
      } else online.showLobby(t(settings.lang, 'offline'));
    },
  });

  const onlineMessages = new OnlineGameMessageController({
    waiting: () => online.showLobby(t(settings.lang, 'searching'), false),
    room: (code) => online.showLobby(t(settings.lang, 'roomOpen'), false, code),
    error: (reason) => {
      leaveServer();
      const errorKey =
        reason === 'noRoom' ? 'noRoom' :
        reason === 'language' ? 'roomLanguage' :
        reason === 'selfMatch' ? 'selfMatch' :
        reason === 'alreadyInMatch' ? 'alreadyInMatch' : 'offline';
      online.showLobby(t(settings.lang, errorKey));
    },
    start: (message) => {
      onlineRivalName = message.opponent || t(settings.lang, 'opponent');
      onlineRivalAvatar = message.opponentAvatar;
      if (ui.online.open) ui.online.close('started');
      resultDialog.close();
      startRound('pvp', {
        seed: message.seed,
        delay: 0,
        language: message.lang,
        durationMs: message.durationMs,
      });
      jokers = message.stars;
      void refreshOwnedInventory();
      render();
    },
    pick: (tiles) => {
      opponentPickSeqs = [...tiles];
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
      if (message.id !== undefined && !wordSubmission.handleRejected(message.id)) {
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
      // The server sends each player their own post-match rating. Update the profile
      // immediately so the menu does not show the pre-match value until a page reload.
      currentPvpRating = message.rating;
      menuPlayerRating.textContent = String(message.rating);
      renderVsPlayerRating();
      const change =
        message.ratingChange > 0 ? `+${message.ratingChange}` : String(message.ratingChange);
      endRound(
        `${t(settings.lang, key)} · ${t(settings.lang, 'rating')}: ${message.rating} (${change})`,
      );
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
    protectFromExplosion: (tiles) => {
      if (roundController.round?.kind === 'bot') return [];
      const selected = tiles.filter((tile) => tracker.includes(tile));
      if (selected.length === 0 || shields <= 0) return [];
      // Physics removes every tile in the blast before the shield callback runs. Only restore
      // selected letters after confirming that a shield charge is available.
      game.restoreTiles(selected);
      shields--;
      if (roundController.round?.kind === 'pvp' || roundController.round?.kind === 'daily') {
        void persistConsumedInventoryItem('shield');
      }
      hud.renderShields(shields, settings.lang);
      const at = floatPosition(
        selected.map((tile) => tile.body.position),
        ui.fieldWrap.clientWidth,
        ui.fieldWrap.clientHeight,
      );
      showShieldFloat(ui.fieldWrap, at);
      return selected;
    },
    removeFromField: (tile) => game.removeTiles([tile]),
    submitWord,
    clearWord,
    collectJoker,
    defuseBomb,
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
        showScoreFloat(ui.fieldWrap, at, `🤖 ${pointsText(points)}`, word, 'bot');
        bumpScore(ui.vsBotScore);
      },
      onMiss() {
        // The bot's incorrect guesses are intentionally silent.
      },
    },
  );

  /** Whether the other side of a round of this kind is a person, shown by name and initial. */
  function versusPlayer(kind: RoundKind): boolean {
    return kind === 'pvp';
  }

  const roundLifecycle = new RoundLifecycleController({
    rounds: roundController,
    game,
    bot: botController,
    words: wordSubmission,
    language: () => settings.lang,
    difficulty: () => 'medium',
    opponentName: () => onlineRivalName,
    setMode(kind, opponentName) {
      document.getElementById('app')!.dataset.mode = kind;
      ui.vsBotLabel.textContent = versusPlayer(kind) ? opponentName : t(settings.lang, 'bot');
      const isPvp = kind === 'pvp';
      const playerAvatar = vkPlayerAvatar();
      const opponentAvatar = isPvp ? onlineRivalAvatar : undefined;

      ui.vsAvatarImage.onerror = () => {
        ui.vsAvatarImage.hidden = true;
        ui.vsAvatarInitial.hidden = false;
      };
      ui.vsAvatarImage.hidden = !playerAvatar;
      if (playerAvatar) ui.vsAvatarImage.src = playerAvatar;
      else ui.vsAvatarImage.removeAttribute('src');
      ui.vsAvatarInitial.hidden = Boolean(playerAvatar);

      ui.vsRivalAvatarImage.onerror = () => {
        ui.vsRivalAvatarImage.hidden = true;
        ui.vsRivalInitial.hidden = false;
      };
      ui.vsRivalAvatarImage.hidden = !opponentAvatar;
      if (opponentAvatar) ui.vsRivalAvatarImage.src = opponentAvatar;
      else ui.vsRivalAvatarImage.removeAttribute('src');
      ui.vsRivalInitial.hidden = Boolean(opponentAvatar);
      ui.vsRivalInitial.textContent = opponentName.charAt(0).toUpperCase();
      ui.vsBotIcon.style.display = isPvp ? 'none' : '';
      const playerName = vkPlayerName() ?? auth.name() ?? t(settings.lang, 'player');
      ui.vsYouLabel.textContent = kind === 'bot' || kind === 'daily'
        ? playerName
        : t(settings.lang, 'you');
      ui.vsAvatarInitial.textContent = playerName.charAt(0).toUpperCase();
      renderVsPlayerRating();
      if (isPvp) void refreshPvpPlayerRating();
      if (kind === 'bot' || kind === 'daily') {
        void auth.ready().then(() => {
          if (roundController.round?.kind === kind) {
            ui.vsYouLabel.textContent = vkPlayerName() ?? auth.name() ?? t(settings.lang, 'player');
          }
        });
      }
      sentPicks = '';
      opponentPickSeqs = [];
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
    hideMenuClose: () => {
      ui.menuClose.hidden = true;
    },
    setJokers: (count) => {
      jokers = count;
    },
    resetRivalScore: () => {
      rivalScore = 0;
    },
    onFinished(finished, title) {
      result = { kind: finished.kind, timeUp: finished.timeUp, title };
      renderResult();
    },
    showResult: () => resultDialog.show(),
  });

  async function startDailyChallenge(): Promise<void> {
    try {
      await auth.ready();
      const challenge = await fetchDailyChallenge(settings.lang);
      const token = auth.accessToken();
      if (!token) throw new Error('Missing player session token');

      // Daily Challenge uses the player's real provider-scoped inventory, not a fixed loadout.
      const inventory = await fetchPlayerInventory(token);
      ownedInventory = inventory;
      renderOwnedInventory();
      dailyBestScore = undefined;
      try {
        const leaderboard = await fetchDailyLeaderboard(challenge.date, settings.lang, token);
        dailyBestScore = leaderboard.player?.score ?? null;
      } catch {
        // The challenge remains playable if the leaderboard service is temporarily unavailable.
      }
      renderDailyBest();

      dailyChallengeDate = challenge.date;
      resultDialog.close();
      startRound('daily', {
        seed: challenge.seed,
        delay: 0,
        initialJokers: inventory.joker,
        initialShields: inventory.shield,
      });
    } catch (error) {
      console.error('Failed to start Daily Challenge:', error);
      showToast(t(settings.lang, 'offline'), 'bad');
    }
  }

  function startRound(kind: RoundKind, start?: RoundStart): void {
    applyBackgroundImage(randomBackgroundImage());
    bombDefusers = 5;
    shields = kind === 'bot' ? 0 : (start?.initialShields ?? (kind === 'daily' ? 0 : 5));
    // Keep the authoritative Shop stock visible in PvP and Daily Challenge.
    // Bot / solo rounds use their own round-local stock instead.
    if (kind !== 'pvp' && kind !== 'daily') {
      ownedInventory = undefined;
      inventoryRevision++;
      renderOwnedInventory();
    }
    roundLifecycle.start(kind, start);
    syncBackgroundMusic();
    hud.renderBombDefusers(bombDefusers);
    hud.renderShields(shields, settings.lang);
  }

  function resumeRound(): void {
    roundLifecycle.resume();
    syncBackgroundMusic();
  }

  function dropRound(): void {
    roundLifecycle.drop();
    syncBackgroundMusic();
  }

  function endRound(title?: string): void {
    if (roundController.round?.kind === 'daily' && dailyChallengeDate) {
      void auth.ready().then(() => submitDailyScore({
        score: wordSubmission.score,
        language: settings.lang,
        date: dailyChallengeDate,
      }, auth.accessToken()))
        .then((saved) => {
          dailyBestScore = saved.score;
          renderDailyBest();
          showToast(t(settings.lang, 'dailyScoreSaved'), 'good');
        })
        .catch(() => showToast(t(settings.lang, 'leaderboardFailed'), 'bad'));
    }
    roundLifecycle.end(title);
    syncBackgroundMusic();
  }

  /** Builds the result window's title and score presentation for the completed round. */
  function renderResult(): void {
    if (!result) return;
    const lang = settings.lang;
    const view = roundResultController.build({
      kind: result.kind,
      timeUp: result.timeUp,
      title: result.title,
      playerScore: wordSubmission.score,
      rivalScore,
    });
    const opponentName = onlineRivalName;
    resultDialog.render(
      view,
      {
        opponent: opponentName,
        bot: t(lang, 'bot'),
      },
      (key) => t(lang, key),
    );
  }

  /** Closing the result: "Play again" starts the same kind of round; otherwise the menu stays. */
  function closeResult(): void {
    const again = resultDialog.returnValue === 'again';
    resultDialog.returnValue = '';
    result = undefined;
    roundController.clearFinished();
    if (!again) return;
    if (roundController.lastKind === 'pvp') openOnline();
    else if (roundController.lastKind === 'daily') void startDailyChallenge();
    else startRound(roundController.lastKind);
  }

  /** A tapped star leaves the field and joins the player's stock; with a full stock it stays. */
  function collectJoker(tile: Tile): void {
    const kind = roundController.round?.kind;
    if (kind === 'daily' || kind === 'bot') return;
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

  /** A bomb tap consumes one anti-bomb charge and removes that bomb from the field. */
  function defuseBomb(tile: Tile): void {
    if (bombDefusers <= 0 || !roundController.round || wordSubmission.pending !== undefined) {
      return;
    }
    bombDefusers--;
    game.popTile(tile);
    bumpScore(ui.badDefuserCount.parentElement ?? ui.badDefuserCount);
    render();
  }

  /** The joker button (or *): puts a star from the stock into the word, at most one per word. */
  function useJoker(): void {
    if (!roundController.round || roundController.round.kind === 'bot' || !ui.menu.hidden) return;
    if (tracker.includes(HAND_JOKER)) {
      showToast(t(settings.lang, 'oneJoker'), 'bad');
      return;
    }
    if (jokers === 0) {
      showToast(t(settings.lang, 'noJokers'), 'bad');
      return;
    }
    tracker.add(HAND_JOKER);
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

    if (outcome.items.includes(HAND_JOKER) && roundController.round?.kind !== 'bot') {
      jokers--;
      if (roundController.round?.kind === 'daily') void persistConsumedInventoryItem('joker');
    }
    const tiles = outcome.items.filter(isTile);
    const at = floatPosition(
      tiles.map((tile) => tile.body.position),
      ui.fieldWrap.clientWidth,
      ui.fieldWrap.clientHeight,
    );
    game.removeTiles(tiles);
    if (roundController.round?.kind === 'daily') game.addTiles(tiles.length);
    showScoreFloat(ui.fieldWrap, at, pointsText(outcome.basePoints), outcome.word);
    if (outcome.bonusPoints > 0) {
      // Show the bonus only after the word/points popup has finished, so the two never overlap.
      window.setTimeout(() => {
        showScoreFloat(
          ui.fieldWrap,
          at,
          pointsText(outcome.bonusPoints),
          settings.lang === 'ru'
            ? `БОНУС · ПЕРВОЕ СЛОВО ДЛИНЫ ${outcome.word.length}`
            : `BONUS · FIRST ${outcome.word.length}-LETTER WORD`,
        );
      }, FLOAT_MS + 100);
    }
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
      if (resolution.items.includes(HAND_JOKER)) void persistConsumedInventoryItem('joker');
      for (const item of resolution.items) {
        if (isTile(item)) item.selected = false;
      }
      showScoreFloat(ui.fieldWrap, at, pointsText(message.points - resolution.bonusPoints), word);
      if (resolution.bonusPoints > 0) {
        // Keep the bonus popup separate from the word-points popup.
        window.setTimeout(() => {
          showScoreFloat(
            ui.fieldWrap,
            at,
            pointsText(resolution.bonusPoints),
            settings.lang === 'ru'
              ? `БОНУС · ПЕРВОЕ СЛОВО ДЛИНЫ ${word.length}`
              : `BONUS · FIRST ${word.length}-LETTER WORD`,
          );
        }, FLOAT_MS + 100);
      }
      sounds.play('success');
      bumpScore(ui.vsYouScore);
    } else {
      // Their letters leave the word being built here (a ghost in it has left the field already).
      for (const tile of tiles) tile.selected = false;
      // The controller has removed these tiles from the word being built.
      showScoreFloat(
        ui.fieldWrap,
        at,
        `${onlineRivalName} ${pointsText(message.points - resolution.bonusPoints)}`,
        word,
        'bot',
      );
      if (resolution.bonusPoints > 0) {
        // Keep the opponent's bonus popup separate from their word-points popup.
        window.setTimeout(() => {
          showScoreFloat(
            ui.fieldWrap,
            at,
            pointsText(resolution.bonusPoints),
            settings.lang === 'ru'
              ? `БОНУС · ПЕРВОЕ СЛОВО ДЛИНЫ ${word.length}`
              : `BONUS · FIRST ${word.length}-LETTER WORD`,
            'bot',
          );
        }, FLOAT_MS + 100);
      }
      bumpScore(ui.vsBotScore);
    }
    game.removeTiles(tiles);
    render();
  }

  function showToast(text: string, kind: 'good' | 'bad'): void {
    ui.toast.textContent = text;
    ui.toast.className = `toast show ${kind}`;
    clearTimeout(toastTimer);
    toastTimer = window.setTimeout(() => (ui.toast.className = 'toast'), TOAST_MS);
  }

  function render(): void {
    const status = tracker.status();
    const activeRound = roundController.round;
    hud.renderWord({
      word: tracker.word,
      multiplier: wordMultiplier(tracker.items),
      status,
      dictionaryState,
      lang: settings.lang,
      resolved: tracker.resolved,
    });
    if (activeRound) {
      hud.renderBar(
        activeRound.remaining ?? 0,
        wordSubmission.score,
        rivalScore,
        GAME_THEME,
        settings.lang,
        activeRound.kind !== 'solo',
        activeRound.durationMs,
      );
    }
    const botMode = activeRound?.kind === 'bot';
    hud.renderJokers(jokers, tracker.includes(HAND_JOKER), settings.lang);
    hud.renderScanner(botMode || activeRound?.kind === 'pvp', settings.lang);
    hud.renderBombDefusers(bombDefusers);
    hud.renderShields(shields, settings.lang);
    const jokerSlot = ui.jokerButton.closest<HTMLElement>('.powerup-slot');
    const shieldSlot = ui.shieldCounter.closest<HTMLElement>('.powerup-slot');
    if (jokerSlot) jokerSlot.hidden = botMode;
    if (shieldSlot) shieldSlot.hidden = botMode;
    sendPicks();
  }

  function translate(): void {
    hud.translate(settings.lang, () => {});
    leaderboard.render();
    renderDailyBest();
  }

  const dictionaryLoader = new DictionaryLoader(fetchDictionary);

  let dictionaryLanguage: Language = settings.lang;

  async function loadWords(language: Language = settings.lang): Promise<void> {
    await dictionaryLoader.load(language, (state, loaded) => {
      dictionaryLanguage = language;
      dictionaryState = state;
      dictionary = loaded;
      tracker.setDictionary(loaded);
      render();
    });
  }

  const settingsDialog = new SettingsDialogController({
    dialog: ui.dialog,
    settings,
    storage,
    onLanguageChange(lang) {
      // New letters and words: a paused round cannot go on.
      dropRound();
      game.reset(lang);
      translate();
      void loadWords();
      void refreshDailyChallengeBest();
    },
    onSoundChange(enabled) {
      sounds.enabled = enabled;
      syncBackgroundMusic();
      updateSoundButton();
    },
  });

  // One delegated handler covers every UI button. Capture runs before a button's
  // action, so the sound toggle itself still clicks when switching sound off.
  document.addEventListener('click', (event) => {
    if (!settings.sound) return;
    const target = event.target;
    if (!(target instanceof Element)) return;
    const button = target.closest('button');
    if (!button || button.disabled) return;
    sounds.play('clicked');
  }, true);

  ui.menuSettings.addEventListener('click', settingsDialog.open);
  // Closing Settings with X discards edits; only the OK submit button applies them.
  ui.settingsClose.addEventListener('click', () => ui.dialog.close('cancel'));
  // Retry playback after a gesture only while an eligible game round is active.
  window.addEventListener('pointerdown', syncBackgroundMusic);
  window.addEventListener('keydown', syncBackgroundMusic);
  ui.soundButton.addEventListener('click', () => {
    settings.sound = !settings.sound;
    sounds.enabled = settings.sound;
    syncBackgroundMusic();
    saveSettings(settings, storage);
    updateSoundButton();
  });
  ui.menuButton.addEventListener('click', dropRound);
  ui.jokerButton.addEventListener('click', useJoker);
  ui.scannerButton.addEventListener('click', () => {
    const kind = roundController.round?.kind;
    if (kind !== 'bot' && kind !== 'pvp') return;
    const targets =
      kind === 'pvp'
        ? opponentPickSeqs
            .map((seq) => game.tiles().find((tile) => tile.seq === seq))
            .filter((tile): tile is Tile => tile !== undefined)
        : [...botController.selectedTiles];
    if (targets.length === 0) {
      showToast(
        settings.lang === 'ru'
          ? 'Противник пока не собирает слово'
          : 'Opponent is not selecting a word',
        'bad',
      );
      return;
    }
    if (game.scanOpponent(targets)) {
      const word = targets
        .map((tile) => tile.letter)
        .join('')
        .toLocaleUpperCase();
      showToast(
        `${settings.lang === 'ru' ? 'Слово противника' : 'Opponent word'}: ${word}`,
        'good',
      );
      bumpScore(ui.scannerButton);
    }
  });
  ui.menuClose.addEventListener('click', resumeRound);
  ui.playDaily.hidden = false;
  ui.playDaily.addEventListener('click', () => void startDailyChallenge());
  ui.playBot.addEventListener('click', () => startRound('bot'));
  ui.playOnline.hidden = !online.available;
  ui.playOnline.addEventListener('click', openOnline);
  async function startOnlineAction(action: () => Promise<void>): Promise<void> {
    const language = settings.gameLanguage ?? 'ru';
    ui.onlineLanguage.disabled = true;
    try {
      if (dictionaryLanguage !== language || dictionaryState !== 'ready') {
        await loadWords(language);
      }
      if (dictionaryState !== 'ready' || !dictionary) {
        showToast(t(settings.lang, dictionaryState === 'missing' ? 'noDictionary' : 'loadFailed'), 'bad');
        return;
      }
      await action();
    } finally {
      ui.onlineLanguage.disabled = false;
    }
  }

  ui.onlineLanguage.addEventListener('change', () => {
    settings.gameLanguage = ui.onlineLanguage.value as Language;
    saveSettings(settings, storage);
  });
  ui.onlineQuick.addEventListener('click', () => void startOnlineAction(() => online.quickMatch()));
  ui.onlineCreate.addEventListener('click', () => void startOnlineAction(() => online.createRoom()));
  ui.onlineJoin.addEventListener('click', () => void startOnlineAction(() => online.joinRoom()));
  ui.onlineCode.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') {
      e.preventDefault();
      online.joinRoom();
    }
  });
  ui.online.addEventListener('close', () => online.closeDialog());
  ui.dialog.addEventListener('close', settingsDialog.apply);
  resultDialog.addEventListener('close', closeResult);
  // Leaving the page leaves the online match.
  window.addEventListener('pagehide', leaveServer);
  new GameKeyboardController({
    hasActiveRound: () => Boolean(roundController.round),
    isMenuVisible: () => !ui.menu.hidden,
    resume: resumeRound,
    submitWord,
    clearWord,
    useJoker,
  }).attach(window, document);

  function updateSoundButton(): void {
    ui.soundButton.setAttribute('aria-pressed', String(settings.sound));
    ui.soundButton.setAttribute('aria-label', t(settings.lang, settings.sound ? 'soundOff' : 'soundOn'));
    ui.soundButton.title = t(settings.lang, settings.sound ? 'soundOff' : 'soundOn');
    ui.soundButton.dataset.enabled = String(settings.sound);
    ui.soundButton.querySelector<SVGGElement>('#sound-on-icon')!.style.display = settings.sound ? '' : 'none';
    ui.soundButton.querySelector<SVGGElement>('#sound-off-icon')!.style.display = settings.sound ? 'none' : '';
  }

  /** Classic or 8-bit: the page's look (style.css) and the tiles' (the renderer). */
  function applyTheme(): void {
    hud.applyTheme(GAME_THEME, (theme) => game.setTheme(theme));
  }

  applyTheme();
  translate();
  render();
  void loadWords();
}
