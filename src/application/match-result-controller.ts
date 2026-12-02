import type { RoundKind } from '../core/round';

export type MatchResultTitleKey =
  | 'matchWaitingResult'
  | 'friendLeft'
  | 'youWin'
  | 'friendWins'
  | 'draw'
  | 'botWins'
  | 'timeUp';

export interface MatchResultInput {
  kind: RoundKind;
  timeUp: boolean;
  /** A server-provided verdict takes precedence (used by authoritative WebSocket PvP). */
  title?: string;
  playerScore: number;
  rivalScore: number;
  rivalCompletion?: 'final' | 'left' | 'silent';
}

export interface MatchResultView {
  titleKey?: MatchResultTitleKey;
  /** Server-provided title, if any; the presentation layer displays it verbatim. */
  title?: string;
  playerScore: number;
  rivalScore: number;
  showOpponent: boolean;
  againKey: 'newMatch' | 'playAgain';
}

/**
 * Builds the semantic result of a finished round.
 *
 * It owns win/draw/loss and waiting/left decisions, but has no knowledge of translations,
 * dialogs, DOM, or networking. The presentation layer translates titleKey and renders the view.
 */
export class MatchResultController {
  build(input: MatchResultInput): MatchResultView {
    let titleKey: MatchResultTitleKey | undefined;

    if (!input.title) {
      if (input.kind === 'match') {
        if (!input.rivalCompletion) titleKey = 'matchWaitingResult';
        else if (input.rivalCompletion === 'left') titleKey = 'friendLeft';
        else {
          titleKey = this.comparison(
            input.playerScore,
            input.rivalScore,
            true,
          );
        }
      } else if (input.kind === 'bot') {
        titleKey = this.comparison(input.playerScore, input.rivalScore, false);
      } else if (input.timeUp) {
        titleKey = 'timeUp';
      }
    }

    return {
      titleKey,
      title: input.title || undefined,
      playerScore: input.playerScore,
      rivalScore: input.rivalScore,
      showOpponent: input.kind !== 'solo',
      againKey: input.kind === 'match' ? 'newMatch' : 'playAgain',
    };
  }

  private comparison(
    playerScore: number,
    rivalScore: number,
    againstFriend: boolean,
  ): 'youWin' | 'friendWins' | 'botWins' | 'draw' {
    if (playerScore === rivalScore) return 'draw';
    if (playerScore > rivalScore) return 'youWin';
    return againstFriend ? 'friendWins' : 'botWins';
  }
}
