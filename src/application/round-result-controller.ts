import type { RoundKind } from '../core/round';

export type RoundResultTitleKey = 'youWin' | 'botWins' | 'draw' | 'timeUp';

export interface RoundResultInput {
  kind: RoundKind;
  timeUp: boolean;
  /** A server-provided verdict takes precedence for online PvP. */
  title?: string;
  playerScore: number;
  rivalScore: number;
}

export interface RoundResultView {
  titleKey?: RoundResultTitleKey;
  title?: string;
  playerScore: number;
  rivalScore: number;
  showOpponent: boolean;
  againKey: 'playAgain';
}

/** Builds the semantic result of a solo, bot or server-authoritative online round. */
export class RoundResultController {
  build(input: RoundResultInput): RoundResultView {
    let titleKey: RoundResultTitleKey | undefined;

    if (!input.title) {
      if (input.kind === 'bot') {
        titleKey = this.comparison(input.playerScore, input.rivalScore);
      } else if (input.timeUp) {
        titleKey = 'timeUp';
      }
    }

    return {
      titleKey,
      title: input.title || undefined,
      playerScore: input.playerScore,
      rivalScore: input.rivalScore,
      showOpponent: input.kind === 'bot' || input.kind === 'pvp',
      againKey: 'playAgain',
    };
  }

  private comparison(playerScore: number, rivalScore: number): 'youWin' | 'botWins' | 'draw' {
    if (playerScore === rivalScore) return 'draw';
    return playerScore > rivalScore ? 'youWin' : 'botWins';
  }
}
