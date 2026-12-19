import clickedUrl from './audio/clicked.mp3';
import successUrl from './audio/success.mp3';
import purchaseUrl from './audio/purchase.mp3';
import backgroundMusicUrl from './audio/background-music.mp3';

export type SoundName = 'clicked' | 'success' | 'purchase';

const URLS: Record<SoundName, string> = { clicked: clickedUrl, success: successUrl, purchase: purchaseUrl };

/**
 * The game's sound effects (src/audio), played through Web Audio so they start at once, even on
 * phones. The audio context is created on the first sound, which always follows a tap, since
 * browsers only allow audio to start from one. Sounds load on first use; one that fails to load
 * stays silent.
 */
export class Sounds {
  /** Off means silent; set from Settings. */
  enabled = true;
  private context: AudioContext | undefined;
  private readonly buffers = new Map<SoundName, Promise<AudioBuffer | undefined>>();
  private readonly music = new Audio(backgroundMusicUrl);

  constructor() {
    this.music.loop = true;
    this.music.preload = 'auto';
  }

  /** Starts looping background music when sound is enabled. Browser autoplay may require a gesture. */
  startMusic(): void {
    if (!this.enabled || !this.music.paused) return;
    void this.music.play().catch(() => {
      // Autoplay restrictions are handled by retrying on the next user interaction.
    });
  }

  /** Stops the background track immediately when sound is switched off. */
  stopMusic(): void {
    this.music.pause();
    this.music.currentTime = 0;
  }

  play(name: SoundName): void {
    if (!this.enabled || typeof AudioContext === 'undefined') return;
    try {
      this.context ??= new AudioContext();
    } catch {
      return;
    }
    const context = this.context;
    if (context.state === 'suspended') void context.resume();
    void this.buffer(context, name).then((buffer) => {
      if (!buffer || !this.enabled) return;
      const source = context.createBufferSource();
      source.buffer = buffer;
      source.connect(context.destination);
      source.start();
    });
  }

  private buffer(context: AudioContext, name: SoundName): Promise<AudioBuffer | undefined> {
    let buffer = this.buffers.get(name);
    if (!buffer) {
      buffer = fetch(URLS[name])
        .then((response) => response.arrayBuffer())
        .then((data) => context.decodeAudioData(data))
        .catch(() => undefined);
      this.buffers.set(name, buffer);
    }
    return buffer;
  }
}
