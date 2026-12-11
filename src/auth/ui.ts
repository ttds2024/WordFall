import { t, type Language } from '../i18n';
import {
  cleanUrl, enabledProviders, finishLogin, readRedirect, redirectUri, startLogin,
  type AuthConfig, type Profile, type Provider,
} from './auth';
import {
  loadProfile, loadSession, savePending, saveProfile, saveSession, takePending,
  type AccountSession, type AuthStorage,
} from './store';
import { serverUrl } from '../net/match';

const PROVIDER_NAMES: Record<Provider, string> = { yandex: 'Yandex ID', vk: 'VK ID' };
const CONFIG: AuthConfig = {
  yandexClientId: import.meta.env.VITE_YANDEX_CLIENT_ID || undefined,
  vkAppId: import.meta.env.VITE_VK_APP_ID || undefined,
};

function storageOf(get: () => Storage): Storage | undefined {
  try { return get(); } catch { return undefined; }
}

function element<T extends HTMLElement>(selector: string): T {
  const el = document.querySelector<T>(selector);
  if (!el) throw new Error(`Missing ${selector}`);
  return el;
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

async function createProviderSession(provider: Provider, accessToken: string): Promise<AccountSession> {
  return postSession(endpoint(provider === 'vk' ? '/auth/v2/vk' : '/auth/v2/yandex'), { accessToken });
}

async function createLaunchSession(launchParams: string, name?: string): Promise<AccountSession> {
  return postSession(endpoint('/auth/v2/vk/launch'), { launchParams, name: name ?? 'VK Player' });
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

/** Sign-in UI and server-issued JWT lifecycle for online play. */
export function setupAuth(
  language: () => Language,
  vkPlayerName: () => string | undefined = () => undefined,
): {
  render(): void;
  name(): string | undefined;
  playerId(): string | undefined;
  sessionToken(): string | undefined;
  accessToken(): string | undefined;
  ready(): Promise<void>;
} {
  const providers = enabledProviders(CONFIG);
  const storage: AuthStorage = {
    local: storageOf(() => window.localStorage),
    session: storageOf(() => window.sessionStorage),
  };
  const ui = {
    account: element('#account'), signedOut: element('#signed-out'), signedIn: element('#signed-in'),
    avatar: element<HTMLImageElement>('#profile-avatar'), name: element('#profile-name'),
    via: element('#profile-via'), signOut: element<HTMLButtonElement>('#sign-out'),
    error: element('#auth-error'),
    buttons: {
      yandex: element<HTMLButtonElement>('#sign-in-yandex'),
      vk: element<HTMLButtonElement>('#sign-in-vk'),
    } satisfies Record<Provider, HTMLButtonElement>,
  };

  let profile: Profile | undefined = loadProfile(storage);
  let session: AccountSession | undefined = loadSession(storage);
  let busy = false;
  let failed = false;
  let readyPromise: Promise<void> = Promise.resolve();

  function render(): void {
    const lang = language();
    ui.account.hidden = providers.length === 0 && !profile;
    ui.signedOut.hidden = Boolean(profile);
    ui.signedIn.hidden = !profile;
    for (const provider of ['yandex', 'vk'] as const) {
      ui.buttons[provider].hidden = !providers.includes(provider);
      ui.buttons[provider].disabled = busy;
    }
    ui.error.textContent = busy ? t(lang, 'signingIn') : failed ? t(lang, 'signInFailed') : '';
    ui.error.hidden = !busy && !failed;
    if (profile) {
      ui.name.textContent = profile.name;
      ui.via.textContent = PROVIDER_NAMES[profile.provider];
      ui.avatar.hidden = !profile.avatar;
      if (profile.avatar) ui.avatar.src = profile.avatar;
      else ui.avatar.removeAttribute('src');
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

  async function signIn(provider: Provider): Promise<void> {
    busy = true;
    failed = false;
    render();
    const { url, pending } = await startLogin(provider, CONFIG, redirectUri(location));
    savePending(storage, pending);
    location.assign(url);
  }

  async function finishRedirect(): Promise<void> {
    const url = new URL(location.href);
    const pending = takePending(storage);
    const result = readRedirect(url, pending);
    if (result.kind === 'none') return;
    history.replaceState(history.state, '', cleanUrl(url));
    if (result.kind === 'error') { failed = true; render(); return; }

    busy = true;
    render();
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
      failed = true;
    } finally {
      busy = false;
      render();
    }
  }

  for (const provider of providers) {
    ui.buttons[provider].addEventListener('click', () => {
      signIn(provider).catch(() => { busy = false; failed = true; render(); });
    });
  }
  ui.signOut.addEventListener('click', () => {
    profile = undefined;
    session = undefined;
    failed = false;
    saveProfile(storage, undefined);
    saveSession(storage, undefined);
    render();
  });

  const launchParams = new URLSearchParams(location.search);
  const launchPromise = serverUrl() && launchParams.has('vk_user_id') && launchParams.has('sign')
    ? createLaunchSession(location.search, vkPlayerName())
        .then((accountSession) => {
          session = accountSession;
          profile = { provider: 'vk', name: accountSession.name };
          saveSession(storage, session);
          saveProfile(storage, profile);
          history.replaceState(history.state, '', cleanUrl(new URL(location.href)));
        })
        .catch(() => { failed = true; })
    : Promise.resolve();

  readyPromise = Promise.all([launchPromise, finishRedirect()])
    .then(() => ensureIdentitySession())
    .catch(() => { failed = true; render(); })
    .finally(render);
  render();

  return {
    render,
    name: () => profile?.name ?? session?.name,
    playerId: () => session?.playerId,
    sessionToken: () => session?.accessToken,
    accessToken: () => session?.accessToken,
    ready: async () => { await readyPromise; await ensureIdentitySession(); },
  };
}
