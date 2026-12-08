import bridge from '@vkontakte/vk-bridge';

export interface VkPlayerProfile {
  name: string;
}

/**
 * Starts VK Bridge and reads the VK profile name for display in multiplayer.
 * A normal browser or a host without these Bridge methods simply uses the
 * existing guest/Yandex/VK ID name instead.
 */
export async function initializeVkBridge(): Promise<VkPlayerProfile | undefined> {
  try {
    await bridge.send('VKWebAppInit');
  } catch {
    return undefined;
  }

  try {
    const user = await bridge.send('VKWebAppGetUserInfo');
    const name = [user.first_name, user.last_name].filter(Boolean).join(' ').trim();
    return name ? { name } : undefined;
  } catch {
    return undefined;
  }
}
