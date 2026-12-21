import { describe, expect, it, vi } from 'vitest';
import { SettingsDialogController } from './settings-dialog-controller';
import type { Settings } from '../settings';

function createHarness() {
  const settings: Settings = {
    lang: 'en',
    sound: true,
  };
  const controls = {
    lang: { value: 'en' },
    sound: { value: 'true' },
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
  const controller = new SettingsDialogController({
    dialog,
    settings,
    storage,
    onLanguageChange,
    onSoundChange,
  });

  return {
    controller,
    controls,
    dialog,
    settings,
    storage,
    onLanguageChange,
    onSoundChange,
  };
}

describe('SettingsDialogController', () => {
  it('discards changes when the dialog is closed without OK', () => {
    const h = createHarness();
    h.controller.open();
    h.controls.lang.value = 'ru';
    h.controls.sound.value = 'false';
    h.dialog.returnValue = 'cancel';

    h.controller.apply();

    expect(h.settings).toEqual({ lang: 'en', sound: true });
    expect(h.storage.setItem).not.toHaveBeenCalled();
    expect(h.onLanguageChange).not.toHaveBeenCalled();
    expect(h.onSoundChange).not.toHaveBeenCalled();
  });

  it('does not apply an unconfirmed close (for example Escape)', () => {
    const h = createHarness();
    h.controls.lang.value = 'ru';

    h.controller.apply();

    expect(h.settings.lang).toBe('en');
    expect(h.storage.setItem).not.toHaveBeenCalled();
  });

  it('saves and applies language and sound changes after OK', () => {
    const h = createHarness();
    h.controller.open();
    h.controls.lang.value = 'ru';
    h.controls.sound.value = 'false';
    h.dialog.returnValue = 'apply';

    h.controller.apply();

    expect(h.settings).toEqual({ lang: 'ru', sound: false });
    expect(h.storage.setItem).toHaveBeenCalledWith(
      'wordfall.settings',
      JSON.stringify(h.settings),
    );
    expect(h.onLanguageChange).toHaveBeenCalledWith('ru');
    expect(h.onSoundChange).toHaveBeenCalledWith(false);
  });
});
