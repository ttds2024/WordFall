export interface GameKeyboardActions {
  hasOpenDialog(): boolean;
  hasActiveRound(): boolean;
  isMenuVisible(): boolean;
  resume(): void;
  submitWord(): void;
  clearWord(): void;
  useJoker(): void;
}

/** Binds global keyboard shortcuts without coupling the application to game internals. */
export class GameKeyboardController {
  constructor(private readonly actions: GameKeyboardActions) {}

  attach(target: Window, documentTarget: Document): void {
    target.addEventListener('keydown', (event: KeyboardEvent) => {
      if (this.actions.hasOpenDialog() || !this.actions.hasActiveRound()) return;

      if (this.actions.isMenuVisible()) {
        if (event.key === 'Escape') this.actions.resume();
        return;
      }

      if (event.key === 'Enter') this.actions.submitWord();
      else if (event.key === 'Escape' || event.key === 'Backspace') this.actions.clearWord();
      else if (event.key === '*') this.actions.useJoker();
    });
  }
}
