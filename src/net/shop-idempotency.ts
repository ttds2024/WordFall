const STORAGE_PREFIX = 'wordfall.shop.pending-purchase.v1.';

type ShopItemKey = 'joker' | 'shield';

/**
 * Returns the same key until the server confirms a purchase.
 * sessionStorage survives reloads in the same tab, so an uncertain network
 * result can be retried without charging the player twice.
 */
export function getPendingShopPurchaseKey(
  itemKey: ShopItemKey,
  storage: Pick<Storage, 'getItem' | 'setItem'>,
  createKey: () => string = () => crypto.randomUUID(),
): string {
  const storageKey = STORAGE_PREFIX + itemKey;
  const existing = storage.getItem(storageKey);
  if (existing) return existing;

  const key = createKey();
  storage.setItem(storageKey, key);
  return key;
}

export function clearPendingShopPurchaseKey(
  itemKey: ShopItemKey,
  storage: Pick<Storage, 'removeItem'>,
): void {
  storage.removeItem(STORAGE_PREFIX + itemKey);
}
