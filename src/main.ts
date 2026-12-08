import './style.css';
import { startApp } from './app';
import { detectLanguage } from './i18n';
import { detectPlatform, isMobile } from './platform';
import { initializeVkBridge } from './vk-bridge';

const platform = detectPlatform();
document.documentElement.dataset.platform = platform;
// Chooses the background picture: tall for phones and tablets, wide for computers.
document.documentElement.dataset.device = isMobile(
  platform,
  navigator.userAgent,
  navigator.maxTouchPoints,
)
  ? 'mobile'
  : 'desktop';

let vkPlayerName: string | undefined;
// Initialize VK Bridge without blocking game startup in a regular browser.
void initializeVkBridge().then((profile) => {
  vkPlayerName = profile?.name;
});
startApp(detectLanguage(navigator.languages), () => vkPlayerName);
