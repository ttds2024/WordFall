import bridge from '@vkontakte/vk-bridge';

export interface VkPlayerProfile {
  name: string;
  avatar?: string;
}

/**
 * Starts VK Bridge and reads the VK profile name for display in multiplayer.
 * A normal browser or a host without these Bridge methods simply uses the
 * existing guest/Yandex/VK ID name instead.
 */
export async function initializeVkBridge(): Promise<VkPlayerProfile | undefined> {
  const initialize = async (): Promise<VkPlayerProfile | undefined> => {
    try {
      await bridge.send('VKWebAppInit');
      const user = await bridge.send('VKWebAppGetUserInfo');
      const name = [user.first_name, user.last_name].filter(Boolean).join(' ').trim();
      const avatar = user.photo_100 || user.photo_200 || undefined;
      return name ? { name, avatar } : undefined;
    } catch {
      return undefined;
    }
  };

  // Do not let an unsupported Bridge host delay the standalone web client.
  return Promise.race([
    initialize(),
    new Promise<undefined>((resolve) => window.setTimeout(() => resolve(undefined), 1200)),
  ]);
}
