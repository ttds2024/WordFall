import type { RoundKind } from '../core/round';

/** Background music is reserved for active timed game modes, never the menu or solo play. */
export function shouldPlayBackgroundMusic(
  kind: RoundKind | undefined,
  menuVisible: boolean,
  soundEnabled: boolean,
): boolean {
  return soundEnabled && !menuVisible && (kind === 'daily' || kind === 'bot' || kind === 'pvp');
}
