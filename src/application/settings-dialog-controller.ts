import type { Language } from '../i18n';
import { saveSettings, type Difficulty, type Settings, type Theme } from '../settings';

export interface SoundToggle {
  enabled: boolean;
}

export interface SettingsDialogOptions {
  dialog: HTMLDialogElement;
  settings: Settings;
  sounds: SoundToggle;
  storage: Storage | undefined;
  applyTheme: () => void;
  onLanguageChange: (language: Language) => void;
}

/** Owns reading and applying the settings dialog; application-specific effects are injected. */
export class SettingsDialogController {
  constructor(private readonly options: SettingsDialogOptions) {}

  readonly open = (): void => {
    const { dialog, settings } = this.options;
    const form = dialog.querySelector('form')!;
    (form.elements.namedItem('lang') as HTMLSelectElement).value = settings.lang;
    (form.elements.namedItem('sound') as RadioNodeList).value = settings.sound ? 'on' : 'off';
    (form.elements.namedItem('theme') as RadioNodeList).value = settings.theme;
    (form.elements.namedItem('difficulty') as RadioNodeList).value = settings.difficulty;
    dialog.showModal();
  };

  readonly apply = (): void => {
    const { dialog, settings, sounds, storage, applyTheme, onLanguageChange } = this.options;
    const form = dialog.querySelector('form')!;
    const lang = (form.elements.namedItem('lang') as HTMLSelectElement).value as Language;
    settings.sound = (form.elements.namedItem('sound') as RadioNodeList).value === 'on';
    sounds.enabled = settings.sound;
    settings.theme = (form.elements.namedItem('theme') as RadioNodeList).value as Theme;
    settings.difficulty = (form.elements.namedItem('difficulty') as RadioNodeList)
      .value as Difficulty;
    applyTheme();

    if (lang !== settings.lang) {
      settings.lang = lang;
      onLanguageChange(lang);
    }
    saveSettings(settings, storage);
  };
}
