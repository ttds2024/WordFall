import bridge from '@vkontakte/vk-bridge';
import gemsIconUrl from '../images/gems.png';
import { serverUrl } from './match';
import { clearPendingShopPurchaseKey, endShopPurchase, getPendingShopPurchaseKey, tryBeginShopPurchase } from './shop-idempotency';

type ShopItem = { itemKey: 'joker' | 'shield'; quantity: number; ownedQuantity: number; priceGems: number; canAfford: boolean };
type ShopResponse = { currency: 'GEM'; balance: number; items: ShopItem[] };
type PurchaseResponse = { success: boolean; itemKey: string; quantity: number; balance: number };
type SellResponse = PurchaseResponse;
type DailyRewardStatus = { eligible: boolean; claimedToday: number; remainingToday: number; dailyLimit: number; balance: number; rewardGems: number };
type DailyRewardClaimResponse = { success: boolean; balance: number; rewardGems: number };

function pendingSellKey(itemKey: 'joker' | 'shield'): string {
  const key = `wordfall.shop.pending-sell.v1.${itemKey}`;
  const existing = sessionStorage.getItem(key);
  if (existing) return existing;
  const created = crypto.randomUUID();
  sessionStorage.setItem(key, created);
  return created;
}
type GemProduct = { itemKey: string; gems: number; votes: number };

function apiUrl(path: string): string {
  const ws = serverUrl();
  if (!ws) throw new Error('Shop server is not configured');
  const url = new URL(ws);
  url.protocol = url.protocol === 'wss:' ? 'https:' : 'http:';
  url.pathname = url.pathname.replace(/\/ws\/?$/, path);
  url.search = '';
  return url.toString();
}

async function request<T>(path: string, token: string, init?: RequestInit): Promise<T> {
  const response = await fetch(apiUrl(path), {
    ...init,
    headers: {
      Authorization: `Bearer ${token}`,
      ...(init?.body ? { 'Content-Type': 'application/json' } : {}),
      ...init?.headers,
    },
    cache: 'no-store',
  });
  if (!response.ok) {
    if (response.status === 401) throw new Error('SESSION');
    if (response.status === 404) throw new Error('UNAVAILABLE');
    if (response.status === 409) throw new Error('INSUFFICIENT');
    throw new Error(`HTTP ${response.status}`);
  }
  return (await response.json()) as T;
}

/** Read Joker and Shield quantities from the authenticated provider's inventory. */
export async function fetchPlayerInventory(token: string): Promise<{ joker: number; shield: number }> {
  const items = await request<{ itemKey: string; quantity: number }[]>('/economy/v2/inventory', token);
  return {
    joker: items.find((item) => item.itemKey === 'joker')?.quantity ?? 0,
    shield: items.find((item) => item.itemKey === 'shield')?.quantity ?? 0,
  };
}

/** Spend one item from the authenticated player's inventory through the idempotent endpoint. */
export async function spendPlayerInventoryItem(
  token: string,
  itemKey: 'joker' | 'shield',
  idempotencyKey: string,
): Promise<void> {
  await request<{ success: boolean }>('/economy/v2/items/spend', token, {
    method: 'POST',
    body: JSON.stringify({ itemKey, quantity: 1, idempotencyKey }),
  });
}

export interface ShopOptions {
  button: HTMLButtonElement;
  dialog: HTMLDialogElement;
  token: () => string | undefined;
  ready: () => Promise<void>;
  language: () => string;
  onGemsPurchased?: () => void;
  onRewardedAdClaimed?: () => void;
}

/** VK Games-only shop UI backed by the authoritative Gems shop API. */
export function setupShop(options: ShopOptions): void {
  const balance = options.dialog.querySelector<HTMLElement>('#shop-balance')!;
  const status = options.dialog.querySelector<HTMLElement>('#shop-status')!;
  const products = options.dialog.querySelector<HTMLElement>('#shop-products')!;
  const gemProducts = options.dialog.querySelector<HTMLElement>('#shop-gem-products')!;
  const rewardedAdButton = options.dialog.querySelector<HTMLButtonElement>('#shop-rewarded-ad')!;
  const rewardedAdStatus = options.dialog.querySelector<HTMLElement>('#shop-rewarded-ad-status')!;
  const close = options.dialog.querySelector<HTMLButtonElement>('#shop-close')!;
  const title = options.dialog.querySelector<HTMLElement>('#shop-title')!;
  const walletLabel = options.dialog.querySelector<HTMLElement>('.shop-wallet-summary small')!;
  const itemsTitle = options.dialog.querySelector<HTMLElement>('#shop-items-title')!;
  const gemsTitle = options.dialog.querySelector<HTMLElement>('#shop-gems-title')!;
  const ru = () => options.language() === 'ru';
  const text = (en: string, russian: string) => ru() ? russian : en;

  function updateStaticLabels(): void {
    options.button.querySelector('span')!.textContent = text('Inventory', 'Инвентарь');
    title.textContent = text('Inventory', 'Инвентарь');
    close.setAttribute('aria-label', text('Close inventory', 'Закрыть инвентарь'));
    walletLabel.textContent = text('Your balance:', 'Ваш баланс:');
    itemsTitle.textContent = text('Items', 'Предметы');
    gemsTitle.textContent = text('Get more Gems', 'Пополнить Gems');
  }
  function ownedQuantityLabel(itemKey: 'joker' | 'shield', quantity: number): string {
    if (!ru()) {
      const noun = itemKey === 'joker'
        ? (quantity === 1 ? 'Joker' : 'Jokers')
        : (quantity === 1 ? 'Shield' : 'Shields');
      return `You have ${quantity.toLocaleString('en')} ${noun}`;
    }

    const plural = new Intl.PluralRules('ru').select(quantity);
    const nouns = itemKey === 'joker'
      ? { one: 'джокер', few: 'джокера', many: 'джокеров', other: 'джокеров' }
      : { one: 'щит', few: 'щита', many: 'щитов', other: 'щитов' };
    const noun = plural === 'one' ? nouns.one
      : plural === 'few' ? nouns.few
        : plural === 'many' ? nouns.many
          : nouns.other;
    return `У вас ${quantity.toLocaleString('ru')} ${noun}`;
  }
  let busy = false;
  let rewardGems = 25;

  function setStatus(message: string, kind: 'error' | 'success' | 'muted' = 'muted'): void {
    status.textContent = message;
    status.dataset.kind = kind;
  }

  function renderGemProducts(items: GemProduct[]): void {
    gemProducts.replaceChildren();
    for (const item of items) {
      const card = document.createElement('article');
      card.className = 'shop-product shop-gem-product';
      const icon = document.createElement('div');
      icon.className = 'shop-product-icon';
      const gemImage = document.createElement('img');
      gemImage.src = gemsIconUrl;
      gemImage.alt = '';
      gemImage.setAttribute('aria-hidden', 'true');
      icon.append(gemImage);
      const details = document.createElement('div');
      details.className = 'shop-product-details';
      const title = document.createElement('h3');
      title.textContent = `${item.gems.toLocaleString()} Gems`;
      const description = document.createElement('p');
      description.textContent = text('Virtual currency for the Shop.', 'Виртуальная валюта для покупок в магазине.');
      const price = document.createElement('b');
      price.className = 'shop-product-price';
      price.textContent = `${item.votes} VK ${text('votes', 'голосов')}`;
      const buy = document.createElement('button');
      buy.type = 'button';
      buy.className = 'primary shop-buy';
      buy.textContent = text('Buy', 'Купить');
      buy.disabled = busy;
      buy.addEventListener('click', () => void buyGems(item));
      details.append(title, description, price);
      card.append(icon, details, buy);
      gemProducts.append(card);
    }
    if (items.length === 0) {
      gemProducts.textContent = text('Gems purchases are not configured.', 'Покупка Gems пока не настроена.');
    }
  }

  async function loadGemProducts(token: string): Promise<void> {
    const items = await request<GemProduct[]>('/economy/v3/gem-products', token);
    // Keep the client catalog restricted even if an older server still returns gems_1500.
    renderGemProducts(items.filter((item) => item.itemKey === 'gems_100' || item.itemKey === 'gems_500'));
  }

  function setRewardedAdButtonLabel(label: string): void {
    const labelElement = rewardedAdButton.querySelector<HTMLElement>('.shop-rewarded-ad-label');
    if (labelElement) {
      labelElement.textContent = label;
      const hintElement = rewardedAdButton.querySelector<HTMLElement>('.shop-rewarded-ad-reward');
      if (hintElement) hintElement.textContent = `(+${rewardGems} Gems)`;
      else {
        const hint = document.createElement('span');
        hint.className = 'shop-rewarded-ad-reward';
        hint.textContent = `(+${rewardGems} Gems)`;
        rewardedAdButton.append(hint);
      }
      return;
    }
    const icon = document.createElement('span');
    icon.className = 'shop-rewarded-ad-icon';
    icon.setAttribute('aria-hidden', 'true');
    icon.textContent = '⚡';
    const textElement = document.createElement('span');
    textElement.className = 'shop-rewarded-ad-label';
    textElement.textContent = label;
    const hintElement = document.createElement('span');
    hintElement.className = 'shop-rewarded-ad-reward';
    hintElement.textContent = `(+${rewardGems} Gems)`;
    rewardedAdButton.replaceChildren(icon, textElement, hintElement);
  }

  async function loadDailyRewardStatus(token: string): Promise<void> {
    const data = await request<DailyRewardStatus>('/economy/v3/rewarded-ad/status', token);
    rewardGems = data.rewardGems;
    rewardedAdButton.disabled = busy || !data.eligible;
    setRewardedAdButtonLabel(data.eligible
      ? text('Watch Ad', 'Смотреть рекламу')
      : text('Daily limit reached', 'Дневной лимит исчерпан'));
    rewardedAdStatus.textContent = text(
      `${data.remainingToday} of ${data.dailyLimit} ad views remaining today.`,
      `Осталось просмотров сегодня: ${data.remainingToday} из ${data.dailyLimit}.`,
    );
  }

  async function watchRewardedAd(): Promise<void> {
    if (busy || rewardedAdButton.disabled) return;
    busy = true;
    rewardedAdButton.disabled = true;
    setRewardedAdButtonLabel(text('Loading ad…', 'Загружаем рекламу…'));
    setStatus(text(`Watch the video to receive ${rewardGems} Gems.`, `Досмотрите видео, чтобы получить ${rewardGems} Gems.`));
    try {
      await options.ready();
      const token = options.token();
      if (!token) throw new Error('SESSION');

      // VK resolves the rewarded-ad request only when the reward condition is met.
      const adResult = await bridge.send('VKWebAppShowNativeAds', { ad_format: 'reward' });
      if (!adResult.result) {
        setStatus(text('The ad was not completed. No Gems were added.', 'Просмотр не завершён. Gems не начислены.'), 'error');
        return;
      }

      const adEventId = crypto.randomUUID();
      const claim = await request<DailyRewardClaimResponse>('/economy/v3/rewarded-ad/claim', token, {
        method: 'POST',
        body: JSON.stringify({ adEventId }),
      });
      balance.textContent = claim.balance.toLocaleString();
      options.onRewardedAdClaimed?.();
      setStatus(text(`${claim.rewardGems} Gems added to your balance!`, `На баланс начислено ${claim.rewardGems} Gems!`), 'success');
    } catch (error) {
      const reason = error instanceof Error ? error.message : '';
      setStatus(
        reason === 'INSUFFICIENT'
          ? text('The daily ad-view limit has been reached.', 'Достигнут дневной лимит просмотров рекламы.')
          : reason === 'SESSION'
            ? text('Please reopen the game and sign in again.', 'Перезапустите игру и войдите снова.')
            : text('The ad is unavailable or could not be completed. Please try again later.', 'Реклама недоступна или просмотр не завершён. Попробуйте позже.'),
        'error',
      );
    } finally {
      busy = false;
      try {
        await load();
      } catch {
        rewardedAdButton.disabled = true;
      }
    }
  }

  async function waitForGemsCredit(token: string, previousBalance: number, expectedGems: number): Promise<boolean> {
    // VK's payment notification is processed by the server asynchronously after the order box closes.
    for (let attempt = 0; attempt < 60; attempt++) {
      const shop = await request<ShopResponse>('/economy/v3/shop', token);
      balance.textContent = shop.balance.toLocaleString();
      if (shop.balance >= previousBalance + expectedGems) return true;
      if (attempt < 59) await new Promise((resolve) => setTimeout(resolve, 1000));
    }
    return false;
  }
  async function buyGems(item: GemProduct): Promise<void> {
    if (busy) return;
    busy = true;
    setStatus(text('Opening VK payment…', 'Открываем оплату VK…'));
    gemProducts.querySelectorAll<HTMLButtonElement>('button').forEach((button) => { button.disabled = true; });
    try {
      await options.ready();
      const token = options.token();
      if (!token) throw new Error('SESSION');
      const before = await request<ShopResponse>('/economy/v3/shop', token);
      balance.textContent = before.balance.toLocaleString();
      await bridge.send('VKWebAppShowOrderBox', { type: 'item', item: item.itemKey });
      setStatus(text('Waiting for VK to confirm the payment…', 'Ожидаем подтверждения оплаты от VK…'));
      const credited = await waitForGemsCredit(token, before.balance, item.gems);
      if (credited) {
        options.onGemsPurchased?.();
        setStatus(text(item.gems + ' Gems added to your balance!', 'На баланс начислено ' + item.gems + ' Gems!'), 'success');
      } else {
        setStatus(text(
          'Payment confirmation is still pending. Your balance will update when VK confirms the payment.',
          'Подтверждение оплаты ещё не получено. Баланс обновится после подтверждения платежа VK.',
        ), 'muted');
      }
      await load();
    } catch (error) {
      const reason = error instanceof Error ? error.message : '';
      setStatus(reason === 'SESSION'
        ? text('Please reopen the game and sign in again.', 'Перезапустите игру и войдите снова.')
        : text('Payment was cancelled or VK Payments is unavailable.', 'Оплата отменена или VK Payments недоступен.'), 'error');
    } finally {
      busy = false;
      gemProducts.querySelectorAll<HTMLButtonElement>('button').forEach((button) => { button.disabled = false; });
    }
  }

  function render(data: ShopResponse): void {
    balance.textContent = data.balance.toLocaleString();
    products.replaceChildren();
    for (const item of data.items) {
      const isJoker = item.itemKey === 'joker';
      const card = document.createElement('article');
      card.className = `shop-product shop-product-${item.itemKey}`;
      const visual = document.createElement('div');
      visual.className = 'shop-product-visual';
      const icon = document.createElement('div');
      icon.className = 'shop-product-icon';
      icon.setAttribute('aria-hidden', 'true');
      if (isJoker) {
        icon.textContent = '★';
      } else {
        const shieldImage = document.createElement('img');
        shieldImage.src = new URL('../images/shield.png', import.meta.url).href;
        shieldImage.alt = '';
        shieldImage.className = 'shop-shield-image';
        icon.append(shieldImage);
      }
      visual.append(icon);
      const details = document.createElement('div');
      details.className = 'shop-product-details';
      const heading = document.createElement('div');
      heading.className = 'shop-product-heading';
      const title = document.createElement('h3');
      title.textContent = isJoker ? text('Joker', 'Джокер') : text('Shield', 'Щит');
      const description = document.createElement('p');
      description.className = 'shop-product-description';
      description.textContent = isJoker
        ? text('Use a wildcard to complete a word.', 'Заменяет недостающую букву при составлении слова.')
        : text('Protects your selected letters from a bomb blast.', 'Защищает выбранные буквы от взрыва тыквы.');
      heading.append(title, description);
      const owned = document.createElement('p');
      owned.className = 'shop-owned-count';
      owned.dataset.quantity = String(item.ownedQuantity);
      owned.textContent = ownedQuantityLabel(item.itemKey, item.ownedQuantity);
      const price = document.createElement('b');
      price.className = 'shop-product-price';
      price.textContent = `${text('Cost', 'Стоимость')}: ${item.priceGems} ${text('Gem', 'Gem')}`;
      const meta = document.createElement('div');
      meta.className = 'shop-product-meta';
      meta.append(price);
      const controls = document.createElement('div');
      controls.className = 'shop-quantity-controls';
      const decrease = document.createElement('button');
      decrease.type = 'button';
      decrease.className = 'shop-adjust shop-decrease';
      decrease.textContent = '−';
      decrease.setAttribute('aria-label', text('Sell one', 'Продать один'));
      decrease.disabled = busy || item.ownedQuantity <= 0;
      decrease.addEventListener('click', () => void sell(item.itemKey));
      const increase = document.createElement('button');
      increase.type = 'button';
      increase.className = 'shop-adjust shop-increase';
      increase.textContent = '+';
      increase.setAttribute('aria-label', text('Buy one', 'Купить один'));
      increase.disabled = busy || !item.canAfford;
      increase.addEventListener('click', () => void purchase(item.itemKey));
      controls.append(decrease, increase);
      details.append(heading, owned);
      card.append(visual, details, meta, controls);
      products.append(card);
    }
    if (data.items.length === 0) {
      setStatus(text('The shop is temporarily unavailable.', 'Магазин временно недоступен.'), 'error');
    }
  }

  async function load(): Promise<void> {
    await options.ready();
    const token = options.token();
    if (!token) throw new Error('SESSION');
    const data = await request<ShopResponse>('/economy/v3/shop', token);
    render(data);
    await loadGemProducts(token);
    await loadDailyRewardStatus(token);
    setStatus('');
  }

  async function sell(itemKey: 'joker' | 'shield'): Promise<void> {
    if (busy) return;
    busy = true;
    setStatus(text('Returning item…', 'Возвращаем предмет…'));
    products.querySelectorAll<HTMLButtonElement>('button').forEach((button) => { button.disabled = true; });
    try {
      await options.ready();
      const token = options.token();
      if (!token) throw new Error('SESSION');
      const storageKey = `wordfall.shop.pending-sell.v1.${itemKey}`;
      const idempotencyKey = pendingSellKey(itemKey);
      const result = await request<SellResponse>('/economy/v3/shop/sell', token, {
        method: 'POST',
        body: JSON.stringify({ itemKey, idempotencyKey }),
      });
      sessionStorage.removeItem(storageKey);
      balance.textContent = result.balance.toLocaleString();
      await load();
      setStatus(text('Item returned. 1 Gem credited.', 'Предмет возвращён. Начислен 1 Gem.'), 'success');
    } catch (error) {
      const reason = error instanceof Error ? error.message : '';
      setStatus(
        reason === 'INSUFFICIENT'
          ? text('You do not have this item to return.', 'Нет предмета для возврата.')
          : reason === 'SESSION'
            ? text('Please reopen the game and sign in again.', 'Перезапустите игру и войдите снова.')
            : text('Could not return the item. Please try again.', 'Не удалось вернуть предмет. Попробуйте ещё раз.'),
        'error',
      );
      try { await load(); } catch { /* Keep the actionable error visible. */ }
    } finally {
      busy = false;
      products.querySelectorAll<HTMLButtonElement>('.shop-increase').forEach((button) => {
        button.disabled = Number(balance.textContent?.replace(/\D/g, '') ?? 0) < 1;
      });
      products.querySelectorAll<HTMLButtonElement>('.shop-decrease').forEach((button, index) => {
        const item = products.children[index] as HTMLElement | undefined;
        button.disabled = Number(item?.querySelector<HTMLElement>('.shop-owned-count')?.dataset.quantity ?? 0) <= 0;
      });
    }
  }

  async function purchase(itemKey: 'joker' | 'shield'): Promise<void> {
    if (busy || !tryBeginShopPurchase(itemKey)) return;
    busy = true;
    setStatus(text('Processing purchase…', 'Обрабатываем покупку…'));
    products.querySelectorAll<HTMLButtonElement>('button').forEach((button) => { button.disabled = true; });
    try {
      await options.ready();
      const token = options.token();
      if (!token) throw new Error('SESSION');
      const idempotencyKey = getPendingShopPurchaseKey(itemKey, sessionStorage);
      const result = await request<PurchaseResponse>('/economy/v3/shop/purchase', token, {
        method: 'POST',
        body: JSON.stringify({ itemKey, idempotencyKey }),
      });
      // Clear only after the server confirms the transaction. If the response is
      // lost, a retry (including after a page reload) reuses the same key.
      clearPendingShopPurchaseKey(itemKey, sessionStorage);
      balance.textContent = result.balance.toLocaleString();
      setStatus(text('Purchase completed!', 'Покупка выполнена!'), 'success');
      try {
        await load();
        setStatus(text('Purchase completed!', 'Покупка выполнена!'), 'success');
      } catch {
        // The purchase is already committed. Do not report it as failed just
        // because refreshing the shop UI failed.
        setStatus(
          text('Purchase completed. Reopen the Shop to refresh your inventory.', 'Покупка выполнена. Откройте магазин повторно, чтобы обновить инвентарь.'),
          'success',
        );
      }
    } catch (error) {
      const reason = error instanceof Error ? error.message : '';
      if (reason === 'UNAVAILABLE') {
        // Keep transient endpoint availability failures silent in the Shop.
        setStatus('');
      } else {
        setStatus(
          reason === 'INSUFFICIENT'
            ? text('Not enough Gems. Earn or buy more Gems to continue.', 'Недостаточно Gems. Получите или купите ещё Gems.')
            : reason === 'SESSION'
              ? text('Please reopen the game and sign in again.', 'Перезапустите игру и войдите снова.')
              : text('Could not complete the purchase. Please try again.', 'Не удалось выполнить покупку. Попробуйте ещё раз.'),
          'error',
        );
      }
      try { await load(); } catch { /* Keep the actionable error visible. */ }
    } finally {
      busy = false;
      endShopPurchase(itemKey);
      products.querySelectorAll<HTMLButtonElement>('.shop-increase').forEach((button) => {
        button.disabled = Number(balance.textContent?.replace(/[^0-9]/g, '') ?? 0) < 1;
      });
      products.querySelectorAll<HTMLButtonElement>('.shop-decrease').forEach((button, index) => {
        const item = products.children[index] as HTMLElement | undefined;
        button.disabled = Number(item?.querySelector<HTMLElement>('.shop-owned-count')?.dataset.quantity ?? 0) <= 0;
      });
    }
  }

  options.button.hidden = document.documentElement.dataset.runtimePlatform !== 'vk_games';
  updateStaticLabels();
  options.button.addEventListener('click', () => {
    updateStaticLabels();
    setStatus(text('Loading shop…', 'Загружаем магазин…'));
    options.dialog.showModal();
    void load().catch((error: unknown) => {
      const reason = error instanceof Error ? error.message : '';
      if (reason === 'UNAVAILABLE') {
        setStatus('');
      } else {
        setStatus(
          text('Could not load the shop. Check your connection and try again.', 'Не удалось загрузить магазин. Проверьте соединение и попробуйте снова.'),
          'error',
        );
      }
    });
  });
  rewardedAdButton.addEventListener('click', () => void watchRewardedAd());
  close.addEventListener('click', () => options.dialog.close());
}
