import { serverUrl } from './match';
import type { Language } from '../i18n';

export interface LeaderboardEntry {
  name: string;
  avatarUrl?: string | null;
  rating: number;
  wins: number;
  losses: number;
  draws: number;
  isYou: boolean;
}

export interface LeaderboardPlayer extends LeaderboardEntry {
  rank: number;
}

export interface LeaderboardResponse {
  entries: LeaderboardEntry[];
  player: LeaderboardPlayer | null;
}

export async function fetchLeaderboard(
  language: Language,
  accessToken: string | undefined,
): Promise<LeaderboardResponse> {
  const ws = serverUrl();
  if (!ws) throw new Error('Multiplayer server is not configured');
  if (!accessToken) throw new Error('Authentication is required for the leaderboard');
  const url = new URL(ws);
  url.protocol = url.protocol === 'wss:' ? 'https:' : 'http:';
  url.pathname = url.pathname.replace(/\/ws\/?$/, '/leaderboard');
  url.search = new URLSearchParams({ limit: '10', language }).toString();
  const response = await fetch(url, {
    headers: { Authorization: `Bearer ${accessToken}` },
  });
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  return (await response.json()) as LeaderboardResponse;
}
