import type { RoundResultView } from '../application/round-result-controller';
import type { StringKey } from '../i18n';

export interface ResultDialogElements {
  dialog: HTMLDialogElement;
  title: HTMLElement;
  playerScore: HTMLElement;
  rivalScore: HTMLElement;
  rivalLabel: HTMLElement;
  rivalBox: HTMLElement;
  againButton: HTMLButtonElement;
}

export interface ResultDialogLabels {
  opponent: string;
  bot: string;
}

/** Owns the result window's DOM and native dialog lifecycle; it contains no game rules. */
export class ResultDialog {
  constructor(private readonly elements: ResultDialogElements) {}

  render(
    view: MatchResultView,
    labels: ResultDialogLabels,
    translate: (key: StringKey) => string,
  ): void {
    const title = view.title ?? (view.titleKey ? translate(view.titleKey) : '');
    this.elements.title.textContent = title;
    this.elements.title.hidden = !title;
    this.elements.playerScore.textContent = String(view.playerScore);
    this.elements.rivalScore.textContent = String(view.rivalScore);
    this.elements.rivalLabel.textContent = view.showOpponent ? labels.opponent : labels.bot;
    this.elements.rivalBox.hidden = !view.showOpponent;
    this.elements.againButton.textContent = translate(view.againKey);
  }

  show(): void {
    this.elements.dialog.showModal();
  }

  close(): void {
    this.elements.dialog.close();
  }

  get returnValue(): string {
    return this.elements.dialog.returnValue;
  }

  set returnValue(value: string) {
    this.elements.dialog.returnValue = value;
  }

  addEventListener(type: 'close', listener: EventListener): void {
    this.elements.dialog.addEventListener(type, listener);
  }
}
