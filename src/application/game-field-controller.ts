import type { GameHandlers } from '../game/game';
import type { Tile } from '../game/physics';
import type { RoundKind } from '../core/round';

export interface GameFieldActions {
  roundKind(): RoundKind | undefined;
  hasPendingWord(): boolean;
  isInWord(tile: Tile): boolean;
  addToWord(tile: Tile): void;
  removeFromWord(tiles: readonly Tile[]): void;
  protectFromExplosion(tiles: readonly Tile[]): readonly Tile[];
  removeFromField(tile: Tile): void;
  submitWord(): void;
  clearWord(): void;
  collectJoker(tile: Tile): void;
  defuseBomb(tile: Tile): void;
  playClick(): void;
  render(): void;
  invalidateBot(changed: readonly Tile[]): void;
  sendSpell(hat: number, changed: readonly Tile[]): void;
  advanceRound(elapsedMs: number): boolean;
  updateBot(elapsedMs: number): void;
  endRound(): void;
}

/** Translates field events into game actions without putting field rules in the app composition root. */
export class GameFieldController implements GameHandlers {
  constructor(private readonly actions: GameFieldActions) {}

  onTap(tile: Tile): void {
    const a = this.actions;
    if (tile.kind === 'bomb') {
      if (!a.hasPendingWord()) a.defuseBomb(tile);
      return;
    }
    if (tile.kind === 'hat') return;
    if (tile.bot && a.roundKind() !== 'pvp') return;
    if (a.hasPendingWord()) return;

    if (tile.kind === 'joker') {
      a.collectJoker(tile);
      return;
    }
    if (a.isInWord(tile)) {
      a.submitWord();
      return;
    }

    if (tile.kind === 'ghost') a.removeFromField(tile);
    else tile.selected = true;
    a.addToWord(tile);
    a.playClick();
    a.render();
  }

  onTapEmpty(): void {
    this.actions.clearWord();
  }

  onExplode(destroyed: Tile[]): void {
    const protectedTiles = new Set(this.actions.protectFromExplosion(destroyed));
    this.actions.removeFromWord(destroyed.filter((tile) => !protectedTiles.has(tile)));
    this.actions.render();
  }

  onSpell(hat: number, changed: Tile[]): void {
    if (changed.length === 0) return;
    this.actions.invalidateBot(changed);
    if (this.actions.roundKind() === 'pvp') this.actions.sendSpell(hat, changed);
    this.actions.render();
  }

  onFrame(_now: number, elapsed: number): void {
    const kind = this.actions.roundKind();
    if (!kind) return;
    if (this.actions.advanceRound(elapsed) && kind !== 'pvp') {
      this.actions.endRound();
      return;
    }
    this.actions.updateBot(elapsed);
    this.actions.render();
  }
}
