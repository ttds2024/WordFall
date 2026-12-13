import type { RuntimePlatform } from './platform';

export interface PlatformLaunchContext {
  platform: RuntimePlatform;
  language?: string;
  launchId?: string;
}

export interface PlatformProfile {
  subject?: string;
  displayName?: string;
  avatarUrl?: string;
}

/** Platform payment responses are opaque and must be verified by the backend. */
export interface PlatformPurchaseResult {
  platform: RuntimePlatform;
  productId: string;
  receipt: string;
  transactionId?: string;
}

export interface PaymentAdapter {
  purchase(productId: string, orderId: string): Promise<PlatformPurchaseResult>;
}

export interface RewardedAdResult {
  completed: boolean;
  placementId: string;
  providerEventId?: string;
}

export interface RewardedAdsAdapter {
  showRewardedAd(placementId: string): Promise<RewardedAdResult>;
}

export interface PlatformAdapter {
  readonly platform: RuntimePlatform;
  initialize(): Promise<void>;
  getLaunchContext(): Promise<PlatformLaunchContext>;
  getProfile?(): Promise<PlatformProfile | undefined>;
  payments?: PaymentAdapter;
  rewardedAds?: RewardedAdsAdapter;
}

export class UnsupportedPlatformFeatureError extends Error {
  constructor(platform: RuntimePlatform, feature: 'payments' | 'rewarded ads') {
    super(`${feature} are not available on ${platform}`);
    this.name = 'UnsupportedPlatformFeatureError';
  }
}

/**
 * Safe baseline adapter. Vendor-specific adapters implement optional payment and ad
 * capabilities only after the platform SDK and server verification flow are integrated.
 */
export class BasePlatformAdapter implements PlatformAdapter {
  payments?: PaymentAdapter;
  rewardedAds?: RewardedAdsAdapter;

  constructor(readonly platform: RuntimePlatform) {}

  async initialize(): Promise<void> {}

  async getLaunchContext(): Promise<PlatformLaunchContext> {
    return { platform: this.platform };
  }
}

export class VkGamesPlatformAdapter extends BasePlatformAdapter {
  constructor() { super('vk_games'); }
}
export class VkMiniAppsPlatformAdapter extends BasePlatformAdapter {
  constructor() { super('vk_mini_apps'); }
}
export class YandexGamesPlatformAdapter extends BasePlatformAdapter {
  constructor() { super('yandex_games'); }
}
export class OkLegacyPlatformAdapter extends BasePlatformAdapter {
  constructor() { super('ok_legacy'); }
}
export class WebPlatformAdapter extends BasePlatformAdapter {
  constructor(platform: 'web' | 'android' | 'ios') { super(platform); }
}

export function createPlatformAdapter(platform: RuntimePlatform): PlatformAdapter {
  switch (platform) {
    case 'vk_games': return new VkGamesPlatformAdapter();
    case 'vk_mini_apps': return new VkMiniAppsPlatformAdapter();
    case 'yandex_games': return new YandexGamesPlatformAdapter();
    case 'ok_legacy': return new OkLegacyPlatformAdapter();
    case 'web':
    case 'android':
    case 'ios': return new WebPlatformAdapter(platform);
  }
}
