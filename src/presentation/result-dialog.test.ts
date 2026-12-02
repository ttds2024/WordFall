import { describe, expect, it, vi } from 'vitest';
import type { MatchResultView } from '../application/match-result-controller';
import { ResultDialog } from './result-dialog';

function createDialog() {
  const title = { textContent: '', hidden: false };
  const playerScore = { textContent: '' };
  const rivalScore = { textContent: '' };
  const rivalLabel = { textContent: '' };
  const rivalBox = { hidden: false };
  const againButton = { textContent: '' };
  const dialog = {
    returnValue: '',
    showModal: vi.fn(),
    close: vi.fn(),
    addEventListener: vi.fn(),
  };
  const view = new ResultDialog({
    dialog: dialog as unknown as HTMLDialogElement,
    title: title as unknown as HTMLElement,
    playerScore: playerScore as unknown as HTMLElement,
    rivalScore: rivalScore as unknown as HTMLElement,
    rivalLabel: rivalLabel as unknown as HTMLElement,
    rivalBox: rivalBox as unknown as HTMLElement,
    againButton: againButton as unknown as HTMLButtonElement,
  });

  return { view, title, playerScore, rivalScore, rivalLabel, rivalBox, againButton, dialog };
}

describe('ResultDialog', () => {
  const translate = (key: string) => `translated:${key}`;

  it('renders a localized result and opponent scores', () => {
    const ui = createDialog();
    const result: MatchResultView = {
      titleKey: 'friendWins',
      playerScore: 120,
      rivalScore: 180,
      showOpponent: true,
      againKey: 'newMatch',
    };

    ui.view.render(result, { opponent: 'Alex', bot: 'Bot' }, translate);

    expect(ui.title).toEqual({ textContent: 'translated:friendWins', hidden: false });
    expect(ui.playerScore.textContent).toBe('120');
    expect(ui.rivalScore.textContent).toBe('180');
    expect(ui.rivalLabel.textContent).toBe('Alex');
    expect(ui.rivalBox.hidden).toBe(false);
    expect(ui.againButton.textContent).toBe('translated:newMatch');
  });

  it('uses the server verdict and hides the opponent for solo play', () => {
    const ui = createDialog();
    ui.view.render(
      {
        title: 'Server verdict',
        playerScore: 50,
        rivalScore: 0,
        showOpponent: false,
        againKey: 'playAgain',
      },
      { opponent: 'Alex', bot: 'Bot' },
      translate,
    );

    expect(ui.title).toEqual({ textContent: 'Server verdict', hidden: false });
    expect(ui.rivalLabel.textContent).toBe('Bot');
    expect(ui.rivalBox.hidden).toBe(true);
    expect(ui.againButton.textContent).toBe('translated:playAgain');
  });

  it('delegates native dialog lifecycle and close events', () => {
    const ui = createDialog();
    const listener = vi.fn();

    ui.view.show();
    ui.view.returnValue = 'again';
    ui.view.addEventListener('close', listener);
    ui.view.close();

    expect(ui.dialog.showModal).toHaveBeenCalledOnce();
    expect(ui.view.returnValue).toBe('again');
    expect(ui.dialog.addEventListener).toHaveBeenCalledWith('close', listener);
    expect(ui.dialog.close).toHaveBeenCalledOnce();
  });
});
