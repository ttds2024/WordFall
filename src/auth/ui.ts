import { t, type Language } from '../i18n';
import {
  cleanUrl,
  enabledProviders,
  finishLogin,
  readRedirect,
  redirectUri,
  startLogin,
  type AuthConfig,
  type Profile,
  type Provider,
} from './auth';
import {
  loadProfile,
  loadSession,
  savePending,
  saveProfile,
  saveSession,
  takePending,
  type AccountSession,
  type AuthStorage,
} from './store';
import { serverUrl } from '../net/match';
import { getPlayerId } from '../net/player-id';

const PROVIDER_NAMES: Record<Provider, string> = { yandex: 'Yandex ID', vk: 'VK ID' };

/** App IDs come from the build (VITE_YANDEX_CLIENT_ID, VITE_VK_APP_ID); unset means hidden. */
const CONFIG: AuthConfig = {
  yandexClientId: import.meta.env.VITE_YANDEX_CLIENT_ID || undefined,
  vkAppId: import.meta.env.VITE_VK_APP_ID || undefined,
};

function storageOf(get: () => Storage): Storage | undefined {
  try {
    return get();
  } catch {
    return undefined;
  }
}

function element<T extends HTMLElement>(selector: string): T {
  const el = document.querySelector<T>(selector);
  if (!el) throw new Error(`Missing ${selector}`);
  return el;
}

/**
 * The sign-in block on the start menu. Finishes a sign-in when the page is the provider's
 * return address. Returns render(), to call when the language changes.
 */
export function setupAuth(
  language: () => Language,
  vkPlayerName: () => string | undefined = () => undefined,
): {
  render(): void;
  /** The signed-in player's name, if any. */
  name(): string | undefined;
  playerId(): string | undefined;
  sessionToken(): string | undefined;
  ready(): Promise<void>;
} {
  const providers = enabledProviders(CONFIG);
  const storage: AuthStorage = {
    local: storageOf(() => window.localStorage),
    session: storageOf(() => window.sessionStorage),
  };
  const ui = {
    account: element('#account'),
    signedOut: element('#signed-out'),
    signedIn: element('#signed-in'),
    avatar: element<HTMLImageElement>('#profile-avatar'),
    name: element('#profile-name'),
    via: element('#profile-via'),
    signOut: element<HTMLButtonElement>('#sign-out'),
    error: element('#auth-error'),
    buttons: {
      yandex: element<HTMLButtonElement>('#sign-in-yandex'),
      vk: element<HTMLButtonElement>('#sign-in-vk'),
    } satisfies Record<Provider, HTMLButtonElement>,
  };

  let profile: Profile | undefined = loadProfile(storage);
  let session: AccountSession | undefined = loadSession(storage);
  // A previous VK ID profile without a server session must re-authenticate before synced play.
  if (profile?.provider === 'vk' && serverUrl() && !session) {
    profile = undefined;
    saveProfile(storage, undefined);
  }
  let busy = false;
  let failed = false;
  let readyPromise: Promise<void> = Promise.resolve();

  const launchParams = new URLSearchParams(location.search);
  if (serverUrl() && launchParams.has('vk_user_id') && launchParams.has('sign')) {
    readyPromise = createLaunchSession(location.search, vkPlayerName())
      .then((accountSession) => {
        session = accountSession;
        profile = { provider: 'vk', name: accountSession.name };
        saveSession(storage, session);
        saveProfile(storage, profile);
      })
      .catch(() => {
        // A bad or expired launch signature must not block guest play. Keep an existing
        // session if the player already linked this browser on an earlier launch.
        if (!session) {
          profile = undefined;
          saveProfile(storage, undefined);
          failed = true;
        }
      })
      .finally(render);
  }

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

  async function signIn(provider: Provider): Promise<void> {
    busy = true;
    failed = false;
    render();
    const { url, pending } = await startLogin(provider, CONFIG, redirectUri(location));
    savePending(storage, pending);
    location.assign(url);
  }

  /** If the page was opened by the provider after sign-in, finish it. */
  async function finishRedirect(): Promise<void> {
    const url = new URL(location.href);
    const pending = takePending(storage);
    const result = readRedirect(url, pending);
    if (result.kind === 'none') return;
    history.replaceState(history.state, '', cleanUrl(url));
    if (result.kind === 'error') {
      failed = true;
      render();
      return;
    }
    busy = true;
    render();
    try {
      profile = await finishLogin(result, CONFIG, redirectUri(location));
      if (profile.provider === 'vk' && profile.accessToken && serverUrl()) {
        session = await createServerSession(profile.accessToken);
        saveSession(storage, session);
      }
      profile = {
        provider: profile.provider,
        name: profile.name,
        avatar: profile.avatar,
      };
      saveProfile(storage, profile);
    } catch {
      profile = undefined;
      session = undefined;
      saveProfile(storage, undefined);
      saveSession(storage, undefined);
      failed = true;
    }
    busy = false;
    render();
  }

  for (const provider of providers) {
    ui.buttons[provider].addEventListener('click', () => {
      signIn(provider).catch(() => {
        busy = false;
        failed = true;
        render();
      });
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

  render();
  readyPromise = Promise.all([readyPromise, finishRedirect()]).then(() => undefined);
  return {
    render,
    name: () => profile?.name,
    playerId: () => session?.playerId,
    sessionToken: () => session?.sessionToken,
    ready: () => readyPromise,
  };
}

async function createServerSession(accessToken: string): Promise<AccountSession> {
  const websocketUrl = serverUrl();
  if (!websocketUrl) throw new Error('Multiplayer server is not configured');
  const endpoint = new URL(websocketUrl);
  endpoint.protocol = endpoint.protocol === 'wss:' ? 'https:' : 'http:';
  endpoint.pathname = endpoint.pathname.replace(/\/ws\/?$/, '/auth/vk');
  endpoint.search = '';
  const response = await fetch(endpoint, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ accessToken, guestPlayerId: getPlayerId() }),
  });
  if (!response.ok) throw new Error(`VK account verification failed (HTTP ${response.status})`);
  const result = (await response.json()) as AccountSession;
  if (!result.playerId || !result.sessionToken || !result.name)
    throw new Error('Invalid account session response');
  return result;
}

async function createLaunchSession(launchParams: string, name?: string): Promise<AccountSession> {
  const websocketUrl = serverUrl();
  if (!websocketUrl) throw new Error('Multiplayer server is not configured');
  const endpoint = new URL(websocketUrl);
  endpoint.protocol = endpoint.protocol === 'wss:' ? 'https:' : 'http:';
  endpoint.pathname = endpoint.pathname.replace(/\/ws\/?$/, '/auth/vk/launch');
  endpoint.search = '';
  const response = await fetch(endpoint, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    referrerPolicy: 'no-referrer',
    body: JSON.stringify({ launchParams, name, guestPlayerId: getPlayerId() }),
  });
  if (!response.ok) throw new Error(`VK launch verification failed (HTTP ${response.status})`);
  const result = (await response.json()) as AccountSession;
  if (!result.playerId || !result.sessionToken || !result.name)
    throw new Error('Invalid account session response');
  return result;
}
