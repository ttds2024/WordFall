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

// Start the game immediately. VK Bridge may take longer than the initial page
// load on mobile; keep the profile in a closure so matchmaking can use it once ready.
let vkProfile: Awaited<ReturnType<typeof initializeVkBridge>>;
startApp(
  detectLanguage(navigator.languages),
  () => vkProfile?.name,
  () => vkProfile?.avatar,
);

// Outside VK, Bridge rejects quickly and the game continues with normal sign-in.
void initializeVkBridge().then((profile) => {
  vkProfile = profile;
});
