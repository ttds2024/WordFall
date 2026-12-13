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
  constructor(readonly platform: RuntimePlatform) {}

  async initialize(): Promise<void> {}

  async getLaunchContext(): Promise<PlatformLaunchContext> {
    return { platform: this.platform };
  }
}

export function createPlatformAdapter(platform: RuntimePlatform): PlatformAdapter {
  // The host-specific implementations are intentionally injected in later integration steps.
  // This factory gives the game a stable contract and a safe web-compatible fallback today.
  return new BasePlatformAdapter(platform);
}
