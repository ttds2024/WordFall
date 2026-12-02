import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MatchController } from './match-controller';
import type { MatchSession } from './match-controller';

function fakeMatch(): MatchSession {
  return {
    sendScore: vi.fn(),
    sendFinal: vi.fn(),
    leave: vi.fn(),
    close: vi.fn(),
  };
}

beforeEach(() => vi.useFakeTimers());
afterEach(() => vi.useRealTimers());

describe('MatchController', () => {
  it('attaches a match and forwards score updates until the rival finishes', () => {
    const onScore = vi.fn();
    const controller = new MatchController({
      isRoundActive: () => true,
      onScore,
      onLeft: vi.fn(),
      onSettled: vi.fn(),
    });
    controller.attach(fakeMatch(), 'Alex');

    expect(controller.active).toBe(true);
    expect(controller.opponentName).toBe('Alex');
    expect(controller.receiveScore(120)).toBe(true);
    expect(onScore).toHaveBeenCalledWith(120);
    expect(controller.receiveFinal(300)).toBe(true);
    expect(controller.rivalDone).toBe('final');
    expect(controller.receiveScore(400)).toBe(false);
  });

  it('sends local score updates and final score through the match', () => {
    const match = fakeMatch();
    const controller = new MatchController({
      isRoundActive: () => true,
      onScore: vi.fn(),
      onLeft: vi.fn(),
      onSettled: vi.fn(),
    });
    controller.attach(match, 'Alex');

    controller.sendScore(80);
    controller.finishLocal(240);

    expect(match.sendScore).toHaveBeenCalledWith(80);
    expect(match.sendFinal).toHaveBeenCalledWith(240);
  });

  it('waits for the rival final score, then settles as silent after the timeout', () => {
    const onSettled = vi.fn();
    const match = fakeMatch();
    let roundActive = true;
    const controller = new MatchController({
      isRoundActive: () => roundActive,
      onScore: vi.fn(),
      onLeft: vi.fn(),
      onSettled,
      waitMs: 500,
    });
    controller.attach(match, 'Alex');

    controller.finishLocal(200);
    roundActive = false;
    vi.advanceTimersByTime(499);
    expect(onSettled).not.toHaveBeenCalled();
    vi.advanceTimersByTime(1);

    expect(controller.rivalDone).toBe('silent');
    expect(onSettled).toHaveBeenCalledWith('silent');
    expect(match.close).toHaveBeenCalledOnce();
    expect(controller.active).toBe(false);
  });

  it('closes after our round when the rival sends their final score later', () => {
    const match = fakeMatch();
    const onScore = vi.fn();
    const controller = new MatchController({
      isRoundActive: () => false,
      onScore,
      onLeft: vi.fn(),
      onSettled: vi.fn(),
    });
    controller.attach(match, 'Alex');

    controller.finishLocal(200);
    expect(controller.active).toBe(true);
    controller.receiveFinal(300);

    expect(onScore).toHaveBeenCalledWith(300);
    expect(match.close).toHaveBeenCalledOnce();
    expect(controller.active).toBe(false);
  });

  it('closes quietly once both players have finished', () => {
    const match = fakeMatch();
    const controller = new MatchController({
      isRoundActive: () => true,
      onScore: vi.fn(),
      onLeft: vi.fn(),
      onSettled: vi.fn(),
    });
    controller.attach(match, 'Alex');

    controller.receiveFinal(300);
    controller.finishLocal(200);

    expect(match.sendFinal).toHaveBeenCalledWith(200);
    expect(match.close).toHaveBeenCalledOnce();
    expect(controller.active).toBe(false);
  });

  it('notifies the rival when leaving an active match and cancels its timeout', () => {
    const match = fakeMatch();
    const controller = new MatchController({
      isRoundActive: () => true,
      onScore: vi.fn(),
      onLeft: vi.fn(),
      onSettled: vi.fn(),
      waitMs: 500,
    });
    controller.attach(match, 'Alex');
    controller.finishLocal(200);
    controller.close(true);
    vi.advanceTimersByTime(500);

    expect(match.leave).toHaveBeenCalledOnce();
    expect(match.close).not.toHaveBeenCalled();
  });

  it('closes without leaving when the rival finishes after our round', () => {
    const match = fakeMatch();
    const controller = new MatchController({
      isRoundActive: () => false,
      onScore: vi.fn(),
      onLeft: vi.fn(),
      onSettled: vi.fn(),
    });
    controller.attach(match, 'Alex');

    controller.receiveLeft();

    expect(match.close).toHaveBeenCalledOnce();
    expect(match.leave).not.toHaveBeenCalled();
    expect(controller.active).toBe(false);
  });

  it('does not settle the same rival twice', () => {
    const onSettled = vi.fn();
    const controller = new MatchController({
      isRoundActive: () => true,
      onScore: vi.fn(),
      onLeft: vi.fn(),
      onSettled,
    });
    controller.attach(fakeMatch(), 'Alex');

    expect(controller.receiveLeft()).toBe(true);
    expect(controller.receiveFinal(100)).toBe(false);
    expect(onSettled).toHaveBeenCalledOnce();
  });

  it('resets the completion state for a new round without dropping the connection', () => {
    const match = fakeMatch();
    const controller = new MatchController({
      isRoundActive: () => true,
      onScore: vi.fn(),
      onLeft: vi.fn(),
      onSettled: vi.fn(),
    });
    controller.attach(match, 'Alex');
    controller.receiveFinal(300);

    controller.resetRound();

    expect(controller.active).toBe(true);
    expect(controller.rivalDone).toBeUndefined();
    expect(match.close).not.toHaveBeenCalled();
  });
});
