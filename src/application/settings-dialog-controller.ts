import type { Language } from '../i18n';
import { saveSettings, type Settings, type Theme } from '../settings';

export interface SettingsDialogOptions {
  dialog: HTMLDialogElement;
  settings: Settings;
  storage: Storage | undefined;
  applyTheme: () => void;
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
    (form.elements.namedItem('botDurationMinutes') as HTMLSelectElement).value = String(
      settings.botDurationMinutes,
    );
    (form.elements.namedItem('theme') as RadioNodeList).value = settings.theme;
    dialog.showModal();
  };

  readonly apply = (): void => {
    const { dialog, settings, storage, applyTheme, onLanguageChange } = this.options;
    if (dialog.returnValue === 'cancel') return;
    const form = dialog.querySelector('form')!;
    const lang = (form.elements.namedItem('lang') as HTMLSelectElement).value as Language;
    const botDurationMinutes = Number(
      (form.elements.namedItem('botDurationMinutes') as HTMLSelectElement).value,
    );
    const selectedTheme = (form.elements.namedItem('theme') as RadioNodeList).value;
    if ([1, 2, 3, 4, 5].includes(botDurationMinutes)) {
      settings.botDurationMinutes = botDurationMinutes;
    }
    if (selectedTheme) settings.theme = selectedTheme as Theme;
    applyTheme();

    if (lang !== settings.lang) {
      settings.lang = lang;
      onLanguageChange(lang);
    }
    saveSettings(settings, storage);
  };
}
