import { Capacitor } from '@capacitor/core';

/** Native container platform; retained for responsive layout and Capacitor behavior. */
export type Platform = 'desktop' | 'android' | 'ios';

/** Distribution host. This is deliberately separate from the native device platform. */
export type RuntimePlatform =
  | 'vk_games'
  | 'vk_mini_apps'
  | 'yandex_games'
  | 'ok_legacy'
  | 'web'
  | 'android'
  | 'ios';

export interface RuntimePlatformSignals {
  search?: string;
  userAgent?: string;
  explicitPlatform?: string;
  hasYandexSdk?: boolean;
  hasOkFapi?: boolean;
}

const RUNTIME_PLATFORMS: readonly RuntimePlatform[] = [
  'vk_games', 'vk_mini_apps', 'yandex_games', 'ok_legacy', 'web', 'android', 'ios',
];

/** Resolve the distribution host without coupling it to any vendor SDK package. */
export function resolveRuntimePlatform(signals: RuntimePlatformSignals = {}): RuntimePlatform {
  const explicit = signals.explicitPlatform?.toLowerCase();
  if (explicit && RUNTIME_PLATFORMS.includes(explicit as RuntimePlatform)) {
    return explicit as RuntimePlatform;
  }

  const params = new URLSearchParams((signals.search ?? '').replace(/^\?/, ''));
  const queryPlatform = params.get('wf_platform')?.toLowerCase();
  if (queryPlatform && RUNTIME_PLATFORMS.includes(queryPlatform as RuntimePlatform)) {
    return queryPlatform as RuntimePlatform;
  }

  if (signals.hasOkFapi) return 'ok_legacy';
  if (signals.hasYandexSdk || params.has('app-id') || params.get('utm_source') === 'yandexgames') {
    return 'yandex_games';
  }
  if (params.has('vk_app_id') || params.has('vk_user_id') || params.has('vk_platform')) {
    return 'vk_games';
  }

  const ua = signals.userAgent ?? '';
  if (/android/i.test(ua)) return 'android';
  if (/iphone|ipad|ipod/i.test(ua)) return 'ios';
  return 'web';
}

export function detectRuntimePlatform(): RuntimePlatform {
  const host = window as Window & {
    YaGames?: unknown;
    FAPI?: unknown;
    WORDFALL_PLATFORM?: string;
  };
  return resolveRuntimePlatform({
    search: window.location.search,
    userAgent: navigator.userAgent,
    explicitPlatform: host.WORDFALL_PLATFORM,
    hasYandexSdk: typeof host.YaGames !== 'undefined',
    hasOkFapi: typeof host.FAPI !== 'undefined',
  });
}

/** Where the game runs natively. Desktop browser is the default. */
export function toPlatform(capacitorPlatform: string): Platform {
  return capacitorPlatform === 'android' || capacitorPlatform === 'ios'
    ? capacitorPlatform
    : 'desktop';
}

export function detectPlatform(): Platform {
  return toPlatform(Capacitor.getPlatform());
}

/**
 * Whether the game runs on a phone or tablet: the native apps, or a browser on Android, iPhone or
 * iPad. iPadOS reports itself as a Mac, so a Mac with a touch screen counts as mobile.
 */
export function isMobile(platform: Platform, userAgent: string, maxTouchPoints: number): boolean {
  if (platform !== 'desktop') return true;
  if (/android|iphone|ipad|ipod/i.test(userAgent)) return true;
  return /macintosh/i.test(userAgent) && maxTouchPoints > 1;
}
