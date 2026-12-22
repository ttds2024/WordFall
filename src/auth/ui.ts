import { t, type Language } from '../i18n';
import {
  cleanUrl, finishLogin, readRedirect, redirectUri,
  type AuthConfig, type Profile,
} from './auth';
import {
  loadProfile, loadSession, saveProfile, saveSession, takePending,
  type AccountSession, type AuthStorage,
} from './store';
import { serverUrl } from '../net/match';

const CONFIG: AuthConfig = {
  yandexClientId: import.meta.env.VITE_YANDEX_CLIENT_ID || undefined,
  vkAppId: import.meta.env.VITE_VK_APP_ID || undefined,
};

function storageOf(get: () => Storage): Storage | undefined {
  try { return get(); } catch { return undefined; }
}

function endpoint(path: string): URL {
  const ws = serverUrl();
  if (!ws) throw new Error('Multiplayer server is not configured');
  const url = new URL(ws);
  url.protocol = url.protocol === 'wss:' ? 'https:' : 'http:';
  url.pathname = url.pathname.replace(/\/ws\/?$/, path);
  url.search = '';
  return url;
}

function isSession(value: Partial<AccountSession> | null): value is AccountSession {
  return Boolean(value && value.provider && value.playerId && value.accessToken &&
    value.refreshToken && value.accessTokenExpiresAtUtc && value.name);
}

async function postSession(url: URL, body: Record<string, string>): Promise<AccountSession> {
  const response = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
    referrerPolicy: 'no-referrer',
  });
  if (!response.ok) throw new Error(`Authentication failed (HTTP ${response.status})`);
  const result = (await response.json()) as Partial<AccountSession>;
  if (!isSession(result)) throw new Error('Invalid authentication response');
  return result;
}

async function createProviderSession(provider: Profile['provider'], accessToken: string): Promise<AccountSession> {
  return postSession(endpoint(provider === 'vk' ? '/auth/v2/vk' : '/auth/v2/yandex'), { accessToken });
}

async function createLaunchSession(
  launchParams: string,
  name?: string,
  avatarUrl?: string,
): Promise<AccountSession> {
  const body: Record<string, string> = { launchParams, name: name ?? 'VK Player' };
  if (avatarUrl) body.avatarUrl = avatarUrl;
  return postSession(endpoint('/auth/v2/vk/launch'), body);
}

async function createGuestSession(name: string): Promise<AccountSession> {
  return postSession(endpoint('/auth/v2/guest'), { name });
}

async function refreshSession(session: AccountSession): Promise<AccountSession> {
  return postSession(endpoint('/auth/v2/refresh'), {
    provider: session.provider, refreshToken: session.refreshToken,
  });
}

function accessTokenIsFresh(session: AccountSession): boolean {
  const expires = Date.parse(session.accessTokenExpiresAtUtc);
  return Number.isFinite(expires) && expires > Date.now() + 60_000;
}

/** Maintains provider/guest identity and server-issued JWTs without a separate menu panel. */
export function setupAuth(
  language: () => Language,
  vkPlayerName: () => string | undefined = () => undefined,
  vkPlayerAvatar: () => string | undefined = () => undefined,
): {
  name(): string | undefined;
  playerId(): string | undefined;
  sessionToken(): string | undefined;
  accessToken(): string | undefined;
  provider(): AccountSession['provider'] | undefined;
  ready(): Promise<void>;
} {
  const storage: AuthStorage = {
    local: storageOf(() => window.localStorage),
    session: storageOf(() => window.sessionStorage),
  };
  let profile: Profile | undefined = loadProfile(storage);
  let session: AccountSession | undefined = loadSession(storage);
  let syncedAvatarKey = '';

  async function syncProfileAvatar(): Promise<void> {
    const avatarUrl = profile?.avatar;
    if (!avatarUrl || !session?.accessToken) return;
    const syncKey = `${session.playerId}:${avatarUrl}`;
    if (syncKey === syncedAvatarKey) return;
    try {
      const response = await fetch(endpoint('/profile/v2/avatar'), {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          Authorization: `Bearer ${session.accessToken}`,
        },
        body: JSON.stringify({ avatarUrl }),
        referrerPolicy: 'no-referrer',
      });
      if (response.ok) syncedAvatarKey = syncKey;
    } catch {
      // The leaderboard simply omits the photo until the profile image can be synced.
    }
  }

  async function ensureIdentitySession(): Promise<void> {
    if (!serverUrl()) return;
    if (profile) {
      if (session?.provider === profile.provider) {
        if (accessTokenIsFresh(session)) return;
        try {
          session = await refreshSession(session);
          saveSession(storage, session);
          return;
        } catch {
          session = undefined;
          profile = undefined;
          saveSession(storage, undefined);
          saveProfile(storage, undefined);
        }
      } else {
        profile = undefined;
        saveProfile(storage, undefined);
      }
    }

    if (session?.provider === 'guest') {
      if (accessTokenIsFresh(session)) return;
      try {
        session = await refreshSession(session);
        saveSession(storage, session);
        return;
      } catch {
        session = undefined;
        saveSession(storage, undefined);
      }
    }

    session = await createGuestSession(t(language(), 'player'));
    saveSession(storage, session);
  }

  async function finishRedirect(): Promise<void> {
    const url = new URL(location.href);
    const pending = takePending(storage);
    const result = readRedirect(url, pending);
    if (result.kind === 'none') return;
    history.replaceState(history.state, '', cleanUrl(url));
    if (result.kind === 'error') return;

    try {
      profile = await finishLogin(result, CONFIG, redirectUri(location));
      if (!profile.accessToken) throw new Error('Provider did not return an access token');
      if (serverUrl()) {
        session = await createProviderSession(profile.provider, profile.accessToken);
        saveSession(storage, session);
      }
      profile = { provider: profile.provider, name: profile.name, avatar: profile.avatar };
      saveProfile(storage, profile);
    } catch {
      profile = undefined;
      session = undefined;
      saveProfile(storage, undefined);
      saveSession(storage, undefined);
    }
  }

  const launchParams = new URLSearchParams(location.search);
  const launchPromise = serverUrl() && launchParams.has('vk_user_id') && launchParams.has('sign')
    ? createLaunchSession(location.search, vkPlayerName(), vkPlayerAvatar())
        .then((accountSession) => {
          session = accountSession;
          profile = {
            provider: 'vk',
            name: vkPlayerName() ?? accountSession.name,
            avatar: vkPlayerAvatar(),
          };
          saveSession(storage, session);
          saveProfile(storage, profile);
          history.replaceState(history.state, '', cleanUrl(new URL(location.href)));
        })
        .catch(() => {})
    : Promise.resolve();

  const readyPromise = Promise.all([launchPromise, finishRedirect()])
    .then(() => ensureIdentitySession())
    .then(() => syncProfileAvatar())
    .catch(() => {});

  return {
    name: () => profile?.name ?? session?.name,
    playerId: () => session?.playerId,
    sessionToken: () => session?.accessToken,
    accessToken: () => session?.accessToken,
    provider: () => session?.provider,
    ready: async () => { await readyPromise; await ensureIdentitySession(); await syncProfileAvatar(); },
  };
}
