import { describe, expect, it } from 'vitest';
import {
  BasePlatformAdapter,
  UnsupportedPlatformFeatureError,
  createPlatformAdapter,
} from './platform-adapters';

describe('platform adapter contracts', () => {
  it('creates a platform-neutral adapter for every supported host', () => {
    for (const platform of [
      'vk_games', 'vk_mini_apps', 'yandex_games', 'ok_legacy', 'web', 'android', 'ios',
    ] as const) {
      expect(createPlatformAdapter(platform).platform).toBe(platform);
    }
  });

  it('does not pretend unsupported payment and ad SDKs are available', async () => {
    const adapter = new BasePlatformAdapter('web');
    expect(adapter.payments).toBeUndefined();
    expect(adapter.rewardedAds).toBeUndefined();
    expect(() => new UnsupportedPlatformFeatureError('web', 'payments')).not.toThrow();
  });

  it('returns a platform launch context without vendor dependencies', async () => {
    const adapter = createPlatformAdapter('yandex_games');
    await adapter.initialize();
    await expect(adapter.getLaunchContext()).resolves.toEqual({ platform: 'yandex_games' });
  });
});
