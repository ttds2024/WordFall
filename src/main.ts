import './style.css';
import './online-language.css';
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

// VK Bridge is available in VK Games on desktop, Android and iOS. Outside VK it
// fails quickly and the game continues with the normal browser sign-in flow.
void initializeVkBridge().then((profile) => {
  startApp(
    detectLanguage(navigator.languages),
    () => profile?.name,
    () => profile?.avatar,
  );
});
