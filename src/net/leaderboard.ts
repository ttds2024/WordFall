import { serverUrl } from './match';

export interface LeaderboardEntry {
  name: string;
  rating: number;
  wins: number;
  losses: number;
  draws: number;
  isYou: boolean;
}

export async function fetchLeaderboard(playerId: string): Promise<LeaderboardEntry[]> {
  const ws = serverUrl();
  if (!ws) throw new Error('Multiplayer server is not configured');
  const url = new URL(ws);
  url.protocol = url.protocol === 'wss:' ? 'https:' : 'http:';
  url.pathname = url.pathname.replace(/\/ws\/?$/, '/leaderboard');
  url.search = new URLSearchParams({ limit: '50', playerId }).toString();
  const response = await fetch(url);
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  return (await response.json()) as LeaderboardEntry[];
}
