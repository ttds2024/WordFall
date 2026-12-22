import type { Language } from '../i18n';
import { serverUrl } from './match';

export interface DailyChallenge {
  date: string;
  seed: number;
  durationMs: number;
}
export interface DailyScore {
  playerId: string;
  name: string;
  avatarUrl?: string | null;
  score: number;
  language: Language;
  date: string;
}
export interface DailyLeaderboardResponse {
  entries: DailyScore[];
  player: (DailyScore & { rank: number }) | null;
}

function endpoint(path: string): URL {
  const ws = serverUrl();
  if (!ws) throw new Error('Daily Challenge requires the multiplayer server');
  const url = new URL(ws);
  url.protocol = url.protocol === 'wss:' ? 'https:' : 'http:';
  url.pathname = path;
  url.search = '';
  return url;
}

function authorization(accessToken: string | undefined): Record<string, string> {
  if (!accessToken) throw new Error('Authentication is required for Daily Challenge scores');
  return { Authorization: `Bearer ${accessToken}` };
}

export async function fetchDailyChallenge(language: Language): Promise<DailyChallenge> {
  const url = endpoint('/daily-challenge/today');
  url.searchParams.set('language', language);
  const response = await fetch(url);
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  return (await response.json()) as DailyChallenge;
}

export async function submitDailyScore(
  score: Pick<DailyScore, 'score' | 'language' | 'date'>,
  accessToken: string | undefined,
): Promise<DailyScore> {
  const response = await fetch(endpoint('/daily-challenge/v2/score'), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...authorization(accessToken) },
    body: JSON.stringify(score),
  });
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  return (await response.json()) as DailyScore;
}

export async function fetchDailyLeaderboard(
  date: string,
  language: Language,
  accessToken: string | undefined,
): Promise<DailyLeaderboardResponse> {
  const url = endpoint('/daily-challenge/v2/leaderboard');
  url.searchParams.set('date', date);
  url.searchParams.set('language', language);
  url.searchParams.set('limit', '10');
  const response = await fetch(url, { headers: authorization(accessToken) });
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  return (await response.json()) as DailyLeaderboardResponse;
}
