import './style.css';
import './online-language.css';
import { startApp } from './app';
import { detectLanguage } from './i18n';
import { detectPlatform, isMobile } from './platform';
import { initializeVkBridge } from './vk-bridge';

const platform = detectPlatform();
document.documentElement.dataset.platform = platform;

// Initialize the game immediately; VK Bridge is optional and must not block
// menu rendering, translations, or registration of game-button handlers.
let vkProfile: Awaited<ReturnType<typeof initializeVkBridge>>;
startApp(detectLanguage(navigator.languages), () => vkProfile?.name, () => vkProfile?.avatar);

void initializeVkBridge().then((profile) => {
  if (!profile) return;
  vkProfile = profile;
  const initial = profile.name.trim().charAt(0).toUpperCase() || '?';
  const name = document.querySelector<HTMLElement>('#menu-player-name');
  const menuAvatar = document.querySelector<HTMLImageElement>('#menu-player-avatar');
  const menuInitial = document.querySelector<HTMLElement>('#menu-player-initial');
  if (name) name.textContent = profile.name;
  if (menuAvatar) {
    menuAvatar.onerror = () => {
      menuAvatar.hidden = true;
      if (menuInitial) menuInitial.hidden = false;
    };
    menuAvatar.hidden = !profile.avatar;
    if (profile.avatar) menuAvatar.src = profile.avatar;
  }
  if (menuInitial) {
    menuInitial.textContent = initial;
    menuInitial.hidden = Boolean(profile.avatar);
  }

  const avatar = document.querySelector<HTMLImageElement>('#vs-avatar-image');
  const avatarInitial = document.querySelector<HTMLElement>('#vs-avatar-initial');
  if (avatar) {
    avatar.onerror = () => {
      avatar.hidden = true;
      if (avatarInitial) avatarInitial.hidden = false;
    };
    avatar.hidden = !profile.avatar;
    if (profile.avatar) avatar.src = profile.avatar;
  }
  if (avatarInitial) {
    avatarInitial.textContent = initial;
    avatarInitial.hidden = Boolean(profile.avatar);
  }
});
