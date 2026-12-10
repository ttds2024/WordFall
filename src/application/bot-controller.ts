import { BOT_ACCURACY, BOT_THINK_MS, BotClock, findWord, pickMiss } from '../core/bot';
import { scoreWord, wordMultiplier } from '../core/scoring';
import type { Dictionary } from '../core/dictionary';
import type { Game } from '../game/game';
import type { Tile } from '../game/physics';

/** The small surface of the word tracker needed by the bot. */
export interface BotWordPort {
  isUsed(word: string): boolean;
  markUsed(word: string): void;
  removeFromWord(tiles: readonly Tile[]): void;
}

export interface BotControllerHandlers {
  onScore(tiles: readonly Tile[], word: string, points: number): void;
  onMiss(tiles: readonly Tile[], word: string): void;
}

/**
 * Owns the bot's decision/thinking lifecycle. It depends on the game through its public API and
 * reports presentation effects through callbacks; it does not know about DOM or UI elements.
 */
export class BotController {
  private clock: BotClock | undefined;
  private readonly bonusLengths = new Set<number>();
  private attempt:
    { tiles: Tile[]; correct: boolean; word: string; remainingMs: number } | undefined;

  constructor(
    private readonly game: Game,
    private readonly dictionary: () => Dictionary | undefined,
    private readonly words: BotWordPort,
    private readonly handlers: BotControllerHandlers,
  ) {}

  /** Tiles in the bot's word while it is thinking. */
  get selectedTiles(): readonly Tile[] {
    return this.attempt?.tiles ?? [];
  }

  start(enabled: boolean): void {
    this.stop();
    this.bonusLengths.clear();
    if (enabled) this.clock = new BotClock();
  }

  stop(): void {
    for (const tile of this.attempt?.tiles ?? []) tile.bot = false;
    this.attempt = undefined;
    this.clock = undefined;
  }

  /** A spell may change a tile the bot is thinking about; that attempt is no longer valid. */
  invalidate(changed: readonly Tile[]): void {
    if (this.attempt?.tiles.some((tile) => changed.includes(tile))) this.stop();
  }

  update(elapsedMs: number): void {
    const dictionary = this.dictionary();
    if (!this.clock || !dictionary) return;

    if (this.attempt) {
      this.attempt.remainingMs -= elapsedMs;
      if (this.attempt.remainingMs <= 0) this.finishAttempt();
    } else if (this.clock.advance(elapsedMs)) {
      this.beginAttempt(dictionary);
    }
  }

  private beginAttempt(dictionary: Dictionary): void {
    const letterTiles = this.game
      .tiles()
      .filter((tile) => tile.kind === 'pumpkin' || tile.kind === 'double');
    const shouldFindWord = Math.random() < BOT_ACCURACY;
    const freeTiles = letterTiles.filter((tile) => !tile.selected);
    const pick =
      this.pickTiles(freeTiles, dictionary, shouldFindWord) ??
      (freeTiles.length < letterTiles.length
        ? this.pickTiles(letterTiles, dictionary, shouldFindWord)
        : undefined);
    if (!pick) return;

    const taken = pick.tiles.filter((tile) => tile.selected);
    for (const tile of taken) tile.selected = false;
    this.words.removeFromWord(taken);
    for (const tile of pick.tiles) tile.bot = true;

    this.attempt = {
      tiles: pick.tiles,
      correct: pick.correct,
      word: pick.tiles.map((tile) => tile.letter).join(''),
      remainingMs: BOT_THINK_MS,
    };
  }

  private pickTiles(
    tiles: Tile[],
    dictionary: Dictionary,
    shouldFindWord: boolean,
  ): { tiles: Tile[]; correct: boolean } | undefined {
    const letters = tiles.map((tile) => tile.letter);
    const word = shouldFindWord
      ? findWord(letters, dictionary.all, (candidate) => this.words.isUsed(candidate))
      : undefined;
    const indices = word ?? pickMiss(letters, (candidate) => dictionary.has(candidate));
    return (
      indices && {
        tiles: indices.map((index) => tiles[index]!),
        correct: word !== undefined,
      }
    );
  }

  private finishAttempt(): void {
    const attempt = this.attempt;
    if (!attempt) return;
    this.attempt = undefined;
    for (const tile of attempt.tiles) tile.bot = false;

    const currentTiles = this.game.tiles();
    if (!attempt.tiles.every((tile) => currentTiles.includes(tile))) return;

    if (attempt.correct && !this.words.isUsed(attempt.word)) {
      const basePoints = scoreWord(attempt.word) * wordMultiplier(attempt.tiles);
      const firstOfLength = !this.bonusLengths.has(attempt.word.length);
      const bonus = firstOfLength ? attempt.word.length * 100 : 0;
      if (firstOfLength) this.bonusLengths.add(attempt.word.length);
      const points = basePoints + bonus;
      this.words.markUsed(attempt.word);
      this.handlers.onScore(attempt.tiles, attempt.word, points);
      this.game.removeTiles(attempt.tiles);
    } else {
      this.handlers.onMiss(attempt.tiles, attempt.word);
    }
  }
}
