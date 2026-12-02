import type { Language } from '../i18n';
import type { Dictionary } from '../core/dictionary';

export type DictionaryLoadState = 'loading' | 'ready' | 'missing' | 'failed';
export type DictionaryFetcher = (language: Language) => Promise<Dictionary | undefined>;

/** Loads dictionaries and ignores stale responses when the language changes mid-request. */
export class DictionaryLoader {
  private requestId = 0;

  constructor(private readonly fetchDictionary: DictionaryFetcher) {}

  async load(
    language: Language,
    onState: (state: DictionaryLoadState, dictionary?: Dictionary) => void,
  ): Promise<void> {
    const requestId = ++this.requestId;
    onState('loading');

    try {
      const dictionary = await this.fetchDictionary(language);
      if (requestId !== this.requestId) return;
      onState(dictionary ? 'ready' : 'missing', dictionary);
    } catch {
      if (requestId !== this.requestId) return;
      onState('failed');
    }
  }

  cancel(): void {
    this.requestId++;
  }
}
