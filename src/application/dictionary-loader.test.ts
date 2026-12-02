import { describe, expect, it, vi } from 'vitest';
import { DictionaryLoader } from './dictionary-loader';
import type { Dictionary } from '../core/dictionary';

describe('DictionaryLoader', () => {
  it('reports loading and then ready with the loaded dictionary', async () => {
    const dictionary = {} as Dictionary;
    const fetchDictionary = vi.fn().mockResolvedValue(dictionary);
    const onState = vi.fn();
    const loader = new DictionaryLoader(fetchDictionary);

    await loader.load('en', onState);

    expect(fetchDictionary).toHaveBeenCalledWith('en');
    expect(onState).toHaveBeenNthCalledWith(1, 'loading');
    expect(onState).toHaveBeenNthCalledWith(2, 'ready', dictionary);
  });

  it('distinguishes a missing dictionary from a failed request', async () => {
    const onMissing = vi.fn();
    await new DictionaryLoader(async () => undefined).load('ru', onMissing);
    expect(onMissing).toHaveBeenLastCalledWith('missing', undefined);

    const onFailure = vi.fn();
    await new DictionaryLoader(async () => {
      throw new Error('network error');
    }).load('ru', onFailure);
    expect(onFailure).toHaveBeenLastCalledWith('failed');
  });

  it('ignores a stale response after a newer request starts', async () => {
    let resolveOld!: (value: Dictionary | undefined) => void;
    const oldRequest = new Promise<Dictionary | undefined>((resolve) => {
      resolveOld = resolve;
    });
    const dictionary = {} as Dictionary;
    const fetchDictionary = vi
      .fn()
      .mockReturnValueOnce(oldRequest)
      .mockResolvedValueOnce(dictionary);
    const onOldState = vi.fn();
    const onNewState = vi.fn();
    const loader = new DictionaryLoader(fetchDictionary);

    const oldLoad = loader.load('en', onOldState);
    await loader.load('ru', onNewState);
    resolveOld(dictionary);
    await oldLoad;

    expect(onNewState).toHaveBeenNthCalledWith(1, 'loading');
    expect(onNewState).toHaveBeenNthCalledWith(2, 'ready', dictionary);
    expect(onOldState).toHaveBeenCalledTimes(1);
    expect(onOldState).toHaveBeenCalledWith('loading');
  });
});
