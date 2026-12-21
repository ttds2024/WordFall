import './style.css';
import './online-language.css';
import { startApp } from './app';
import { detectLanguage } from './i18n';
import { detectPlatform, detectRuntimePlatform, isMobile } from './platform';
import { createPlatformAdapter } from './platform-adapters';
import { initializeVkBridge } from './vk-bridge';

const platform = detectPlatform();
const runtimePlatform = detectRuntimePlatform();
const platformAdapter = createPlatformAdapter(runtimePlatform);
document.documentElement.dataset.platform = platform;
document.documentElement.dataset.runtimePlatform = runtimePlatform;
// The app selects one of the bundled background pictures on startup and for each new round.
document.documentElement.dataset.device = isMobile(
  platform,
  navigator.userAgent,
  navigator.maxTouchPoints,
)
  ? 'mobile'
  : 'desktop';

// VK Bridge is available in VK Games on desktop, Android and iOS. Outside VK it
// fails quickly and the game continues with the normal browser sign-in flow.
void Promise.all([
  platformAdapter.initialize(),
  runtimePlatform === 'vk_games' || runtimePlatform === 'vk_mini_apps'
    ? initializeVkBridge()
    : Promise.resolve(undefined),
]).then(([, profile]) => {
  startApp(
    detectLanguage(navigator.languages),
    () => profile?.name,
    () => profile?.avatar,
  );
});
