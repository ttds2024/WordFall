const STORAGE_PREFIX = 'wordfall.shop.pending-purchase.v1.';

type ShopItemKey = 'joker' | 'shield';

// Shared by every setupShop instance in this page. A per-instance busy flag is
// insufficient if the UI is initialized more than once.
const activePurchases = new Set<ShopItemKey>();
const lastPurchaseStartedAt = new Map<ShopItemKey, number>();
const DOUBLE_CLICK_GUARD_MS = 800;

export function tryBeginShopPurchase(itemKey: ShopItemKey, now = Date.now()): boolean {
  if (activePurchases.has(itemKey)) return false;
  const lastStartedAt = lastPurchaseStartedAt.get(itemKey);
  if (lastStartedAt !== undefined && now - lastStartedAt < DOUBLE_CLICK_GUARD_MS) return false;
  activePurchases.add(itemKey);
  lastPurchaseStartedAt.set(itemKey, now);
  return true;
}

export function endShopPurchase(itemKey: ShopItemKey): void {
  activePurchases.delete(itemKey);
}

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
