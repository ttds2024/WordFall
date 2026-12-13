import type { PendingLogin, Profile, Provider } from './auth';

const PROFILE_KEY = 'wordfall.profile';
const PENDING_KEY = 'wordfall.pendingLogin';
const SESSION_KEY = 'wordfall.accountSession';
const PROVIDERS: readonly Provider[] = ['yandex', 'vk'];

export type SessionProvider = Provider | 'guest';

export interface AccountSession {
  /** Stable WordFall account shared by explicitly linked platform identities. */
  accountId?: string;
  provider: SessionProvider;
  playerId: string;
  accessToken: string;
  refreshToken: string;
  accessTokenExpiresAtUtc: string;
  name: string;
}

export interface AuthStorage {
  local: Storage | undefined;
  session: Storage | undefined;
}

function read(storage: Storage | undefined, key: string): unknown {
  try { return JSON.parse(storage?.getItem(key) ?? 'null'); } catch { return null; }
}

function write(storage: Storage | undefined, key: string, value: unknown): void {
  try {
    if (value === undefined) storage?.removeItem(key);
    else storage?.setItem(key, JSON.stringify(value));
  } catch {
    // Storage can be unavailable (private mode); sign-in then lasts for this visit only.
  }
}

function isProvider(value: unknown): value is Provider {
  return PROVIDERS.includes(value as Provider);
}

function isSessionProvider(value: unknown): value is SessionProvider {
  return value === 'guest' || isProvider(value);
}

export function loadProfile(storage: AuthStorage): Profile | undefined {
  const p = read(storage.local, PROFILE_KEY) as Partial<Profile> | null;
  if (!p || !isProvider(p.provider) || typeof p.name !== 'string') return undefined;
  return { provider: p.provider, name: p.name, avatar: typeof p.avatar === 'string' ? p.avatar : undefined };
}

export function saveProfile(storage: AuthStorage, profile: Profile | undefined): void {
  write(storage.local, PROFILE_KEY, profile ? {
    provider: profile.provider, name: profile.name, avatar: profile.avatar,
  } : undefined);
}

export function takePending(storage: AuthStorage): PendingLogin | undefined {
  const p = read(storage.session, PENDING_KEY) as Partial<PendingLogin> | null;
  write(storage.session, PENDING_KEY, undefined);
  if (!p || !isProvider(p.provider) || typeof p.state !== 'string') return undefined;
  return { provider: p.provider, state: p.state,
    codeVerifier: typeof p.codeVerifier === 'string' ? p.codeVerifier : undefined };
}

export function savePending(storage: AuthStorage, pending: PendingLogin): void {
  write(storage.session, PENDING_KEY, pending);
}

export function loadSession(storage: AuthStorage): AccountSession | undefined {
  const value = read(storage.local, SESSION_KEY) as Partial<AccountSession> | null;
  if (!value || !isSessionProvider(value.provider) ||
      typeof value.playerId !== 'string' || typeof value.accessToken !== 'string' ||
      typeof value.refreshToken !== 'string' || typeof value.accessTokenExpiresAtUtc !== 'string' ||
      typeof value.name !== 'string') return undefined;
  return {
    ...(typeof value.accountId === 'string' ? { accountId: value.accountId } : {}),
    provider: value.provider, playerId: value.playerId, accessToken: value.accessToken,
    refreshToken: value.refreshToken, accessTokenExpiresAtUtc: value.accessTokenExpiresAtUtc,
    name: value.name,
  };
}

export function saveSession(storage: AuthStorage, session: AccountSession | undefined): void {
  write(storage.local, SESSION_KEY, session);
}
