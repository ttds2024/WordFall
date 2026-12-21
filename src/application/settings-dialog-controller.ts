import type { Language } from '../i18n';
import { saveSettings, type Settings } from '../settings';

export interface SettingsDialogOptions {
  dialog: HTMLDialogElement;
  settings: Settings;
  storage: Storage | undefined;
  onLanguageChange: (language: Language) => void;
  onSoundChange: (enabled: boolean) => void;
}

/** Owns reading and applying the settings dialog; application-specific effects are injected. */
export class SettingsDialogController {
  constructor(private readonly options: SettingsDialogOptions) {}

  readonly open = (): void => {
    const { dialog, settings } = this.options;
    dialog.returnValue = '';
    const form = dialog.querySelector('form')!;
    (form.elements.namedItem('lang') as HTMLSelectElement).value = settings.lang;
    (form.elements.namedItem('sound') as HTMLSelectElement).value = String(settings.sound);
    dialog.showModal();
  };

  readonly apply = (): void => {
    const {
      dialog,
      settings,
      storage,
      onLanguageChange,
      onSoundChange,
    } = this.options;
    // Settings are committed only by the explicit OK form submission.
    // X, Escape, backdrop dismissal, and any other close path must discard edits.
    if (dialog.returnValue !== 'apply') return;
    const form = dialog.querySelector('form')!;
    const lang = (form.elements.namedItem('lang') as HTMLSelectElement).value as Language;
    if (lang !== settings.lang) {
      settings.lang = lang;
      onLanguageChange(lang);
    }
    const sound = (form.elements.namedItem('sound') as HTMLSelectElement).value === 'true';
    if (sound !== settings.sound) {
      settings.sound = sound;
      onSoundChange(sound);
    }
    saveSettings(settings, storage);
  };
}
