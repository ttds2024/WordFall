import type { Language } from '../i18n';
import { saveSettings, type Settings } from '../settings';

export interface SettingsDialogOptions {
  dialog: HTMLDialogElement;
  settings: Settings;
  storage: Storage | undefined;
  onLanguageChange: (language: Language) => void;
}

/** Owns reading and applying the settings dialog; application-specific effects are injected. */
export class SettingsDialogController {
  constructor(private readonly options: SettingsDialogOptions) {}

  readonly open = (): void => {
    const { dialog, settings } = this.options;
    dialog.returnValue = '';
    const form = dialog.querySelector('form')!;
    (form.elements.namedItem('lang') as HTMLSelectElement).value = settings.lang;
    dialog.showModal();
  };

  readonly apply = (): void => {
    const { dialog, settings, storage, onLanguageChange } = this.options;
    if (dialog.returnValue === 'cancel') return;
    const form = dialog.querySelector('form')!;
    const lang = (form.elements.namedItem('lang') as HTMLSelectElement).value as Language;
    if (lang !== settings.lang) {
      settings.lang = lang;
      onLanguageChange(lang);
    }
    saveSettings(settings, storage);
  };
}
