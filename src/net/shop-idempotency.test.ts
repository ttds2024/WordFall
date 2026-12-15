import { describe, expect, it } from 'vitest';
import {
  clearPendingShopPurchaseKey,
  endShopPurchase,
  getPendingShopPurchaseKey,
  tryBeginShopPurchase,
} from './shop-idempotency';

function createStorage(): Storage {
  const values = new Map<string, string>();
  return {
    getItem: (key) => values.get(key) ?? null,
    setItem: (key, value) => values.set(key, String(value)),
    removeItem: (key) => values.delete(key),
    clear: () => values.clear(),
    key: (index) => [...values.keys()][index] ?? null,
    get length() { return values.size; },
  } as Storage;
}

describe('shop purchase idempotency keys', () => {
  it('reuses the pending key when a request is retried', () => {
    const storage = createStorage();
    let generated = 0;
    const createKey = () => `purchase-${++generated}`;

    const first = getPendingShopPurchaseKey('joker', storage, createKey);
    const retry = getPendingShopPurchaseKey('joker', storage, createKey);

    expect(first).toBe('purchase-1');
    expect(retry).toBe(first);
    expect(generated).toBe(1);
  });

  it('keeps Joker and Shield operations separate', () => {
    const storage = createStorage();
    const joker = getPendingShopPurchaseKey('joker', storage, () => 'joker-key');
    const shield = getPendingShopPurchaseKey('shield', storage, () => 'shield-key');

    expect(joker).not.toBe(shield);
  });

  it('creates a new key only after the previous purchase is confirmed', () => {
    const storage = createStorage();
    let generated = 0;
    const createKey = () => `purchase-${++generated}`;

    const first = getPendingShopPurchaseKey('shield', storage, createKey);
    clearPendingShopPurchaseKey('shield', storage);
    const next = getPendingShopPurchaseKey('shield', storage, createKey);

    expect(first).toBe('purchase-1');
    expect(next).toBe('purchase-2');
  });

  it('blocks a second handler from starting the same item purchase', () => {
    // Simulates two setupShop instances responding to rapid clicks.
    expect(tryBeginShopPurchase('joker', 1000)).toBe(true);
    expect(tryBeginShopPurchase('joker', 1001)).toBe(false);

    endShopPurchase('joker');
    // Even if the first request completed quickly, a second tap inside the
    // debounce window must not create a fresh idempotency key/purchase.
    expect(tryBeginShopPurchase('joker', 1500)).toBe(false);
    expect(tryBeginShopPurchase('joker', 1801)).toBe(true);
    endShopPurchase('joker');
  });

  it('allows independent item operations without sharing their lock', () => {
    expect(tryBeginShopPurchase('joker', 3000)).toBe(true);
    expect(tryBeginShopPurchase('shield', 3000)).toBe(true);

    endShopPurchase('joker');
    endShopPurchase('shield');
  });
});
