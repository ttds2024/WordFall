import { describe, expect, it, vi } from 'vitest';
import { SettingsDialogController } from './settings-dialog-controller';
import type { Settings } from '../settings';

function createHarness() {
  const settings: Settings = {
    lang: 'en',
    sound: true,
    backgroundImage: 'back1',
  };
  const controls = {
    lang: { value: 'en' },
    sound: { value: 'true' },
    backgroundImage: { value: 'back1' },
  };
  const form = {
    elements: {
      namedItem(name: keyof typeof controls) {
        return controls[name];
      },
    },
  };
  const dialog = {
    returnValue: '',
    querySelector: vi.fn(() => form),
    showModal: vi.fn(),
  } as unknown as HTMLDialogElement;
  const storage = { setItem: vi.fn() } as unknown as Storage;
  const onLanguageChange = vi.fn();
  const onSoundChange = vi.fn();
  const onBackgroundImageChange = vi.fn();
  const controller = new SettingsDialogController({
    dialog,
    settings,
    storage,
    onLanguageChange,
    onSoundChange,
    onBackgroundImageChange,
  });

  return {
    controller,
    controls,
    dialog,
    settings,
    storage,
    onLanguageChange,
    onSoundChange,
    onBackgroundImageChange,
  };
}

describe('SettingsDialogController', () => {
  it('discards changes when the dialog is closed without OK', () => {
    const h = createHarness();
    h.controller.open();
    h.controls.lang.value = 'ru';
    h.controls.sound.value = 'false';
    h.controls.backgroundImage.value = 'back5';
    h.dialog.returnValue = 'cancel';

    h.controller.apply();

    expect(h.settings).toEqual({ lang: 'en', sound: true, backgroundImage: 'back1' });
    expect(h.storage.setItem).not.toHaveBeenCalled();
    expect(h.onLanguageChange).not.toHaveBeenCalled();
    expect(h.onSoundChange).not.toHaveBeenCalled();
    expect(h.onBackgroundImageChange).not.toHaveBeenCalled();
  });

  it('does not apply an unconfirmed close (for example Escape)', () => {
    const h = createHarness();
    h.controls.lang.value = 'ru';

    h.controller.apply();

    expect(h.settings.lang).toBe('en');
    expect(h.storage.setItem).not.toHaveBeenCalled();
  });

  it('saves and applies all changes after OK', () => {
    const h = createHarness();
    h.controller.open();
    h.controls.lang.value = 'ru';
    h.controls.sound.value = 'false';
    h.controls.backgroundImage.value = 'back5';
    h.dialog.returnValue = 'apply';

    h.controller.apply();

    expect(h.settings).toEqual({ lang: 'ru', sound: false, backgroundImage: 'back5' });
    expect(h.storage.setItem).toHaveBeenCalledWith(
      'wordfall.settings',
      JSON.stringify(h.settings),
    );
    expect(h.onLanguageChange).toHaveBeenCalledWith('ru');
    expect(h.onSoundChange).toHaveBeenCalledWith(false);
    expect(h.onBackgroundImageChange).toHaveBeenCalledWith('back5');
  });
});
