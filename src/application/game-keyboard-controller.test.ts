import { describe, expect, it, vi } from 'vitest';
import { GameKeyboardController } from './game-keyboard-controller';

function dispatchKey(target: EventTarget, key: string): void {
  const event = new Event('keydown');
  Object.defineProperty(event, 'key', { value: key });
  target.dispatchEvent(event);
}

describe('GameKeyboardController', () => {
  it('routes shortcuts to game actions while a round is active', () => {
    const target = new EventTarget();
    const documentTarget = { querySelector: vi.fn(() => null) } as unknown as Document;
    const actions = {
      hasActiveRound: () => true,
      isMenuVisible: () => false,
      resume: vi.fn(),
      submitWord: vi.fn(),
      clearWord: vi.fn(),
      useJoker: vi.fn(),
    };

    new GameKeyboardController(actions).attach(target as unknown as Window, documentTarget);
    dispatchKey(target, 'Enter');
    dispatchKey(target, 'Escape');
    dispatchKey(target, '*');

    expect(actions.submitWord).toHaveBeenCalledOnce();
    expect(actions.clearWord).toHaveBeenCalledOnce();
    expect(actions.useJoker).toHaveBeenCalledOnce();
    expect(actions.resume).not.toHaveBeenCalled();
  });

  it('gives open dialogs priority over game shortcuts', () => {
    const target = new EventTarget();
    const documentTarget = { querySelector: vi.fn(() => ({})) } as unknown as Document;
    const actions = {
      hasActiveRound: vi.fn(() => true),
      isMenuVisible: () => false,
      resume: vi.fn(),
      submitWord: vi.fn(),
      clearWord: vi.fn(),
      useJoker: vi.fn(),
    };

    new GameKeyboardController(actions).attach(target as unknown as Window, documentTarget);
    dispatchKey(target, 'Enter');

    expect(actions.hasActiveRound).not.toHaveBeenCalled();
    expect(actions.submitWord).not.toHaveBeenCalled();
  });

  it('resumes instead of clearing when Escape is pressed on the menu', () => {
    const target = new EventTarget();
    const documentTarget = { querySelector: vi.fn(() => null) } as unknown as Document;
    const actions = {
      hasActiveRound: () => true,
      isMenuVisible: () => true,
      resume: vi.fn(),
      submitWord: vi.fn(),
      clearWord: vi.fn(),
      useJoker: vi.fn(),
    };

    new GameKeyboardController(actions).attach(target as unknown as Window, documentTarget);
    dispatchKey(target, 'Escape');

    expect(actions.resume).toHaveBeenCalledOnce();
    expect(actions.clearWord).not.toHaveBeenCalled();
  });
});
