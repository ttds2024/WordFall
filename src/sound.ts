import clickedUrl from './audio/clicked.mp3';
import successUrl from './audio/success.mp3';
import purchaseUrl from './audio/purchase.mp3';
import backgroundMusicUrl from './audio/background-music.mp3';

export type SoundName = 'clicked' | 'success' | 'purchase';

const URLS: Record<SoundName, string> = {
  clicked: clickedUrl,
  success: successUrl,
  purchase: purchaseUrl,
};

const LATE_MS = 400;

/**
 * Sound effects use one Web Audio context. Background music uses a looping media element
 * so it can continue independently while the game is active.
 */
export class Sounds {
  /** Off means silent; set from Settings. */
  enabled = true;
  private context: AudioContext | null = null;
  private readonly buffers = new Map<SoundName, Promise<AudioBuffer | null>>();
  private readonly musicTrack = new Audio(backgroundMusicUrl);
  private musicRequested = false;
  private pauses = 0;

  constructor() {
    this.musicTrack.loop = true;
    this.musicTrack.preload = 'auto';
    this.musicTrack.volume = 0.35;

    // Prepare effects before the player needs them. The context remains suspended until a gesture.
    this.audio();

    if (typeof document !== 'undefined') {
      for (const type of ['pointerdown', 'touchend', 'click', 'keydown']) {
        document.addEventListener(type, this.wake, { capture: true, passive: true });
      }
      document.addEventListener('visibilitychange', this.onVisibilityChange);
    }
  }

  /** Starts looping background music when the active mode and sound setting allow it. */
  startMusic(): void {
    this.musicRequested = true;
    this.wakeMusic();
  }

  /** Stops background music immediately and resets it for the next round. */
  stopMusic(): void {
    this.musicRequested = false;
    this.musicTrack.pause();
    this.musicTrack.currentTime = 0;
  }

  /** Play a decoded effect immediately. A sound that misses its timing window is dropped. */
  play(name: SoundName): void {
    if (!this.enabled || this.pauses > 0) return;
    const context = this.audio();
    if (!context) return;

    this.wake();
    const requestedAt = performance.now();
    void this.buffer(context, name).then((buffer) => {
      if (!buffer || !this.enabled || this.pauses > 0) return;
      if (performance.now() - requestedAt > LATE_MS) return;
      const source = context.createBufferSource();
      source.buffer = buffer;
      source.connect(context.destination);
      source.start();
    });
  }

  /**
   * Temporarily suspends audio, for example while a rewarded ad plays its own audio.
   * The returned function resumes audio and is safe to call more than once.
   */
  pauseSound(): () => void {
    this.pauses++;
    this.context?.suspend().catch(() => {});
    this.musicTrack.pause();
    let resumed = false;
    return () => {
      if (resumed) return;
      resumed = true;
      this.pauses = Math.max(0, this.pauses - 1);
      this.wake();
    };
  }

  private audio(): AudioContext | null {
    if (!this.context) {
      if (typeof AudioContext === 'undefined') return null;
      // iOS Safari: request media playback so effects respect the device's audio session.
      const session = (navigator as Navigator & { audioSession?: { type: string } }).audioSession;
      if (session) {
        try {
          session.type = 'playback';
        } catch {
          // Keep the browser's default audio session.
        }
      }
      try {
        this.context = new AudioContext();
      } catch {
        return null;
      }
      for (const name of Object.keys(URLS) as SoundName[]) {
        void this.buffer(this.context, name);
      }
    }
    return this.context;
  }

  private buffer(context: AudioContext, name: SoundName): Promise<AudioBuffer | null> {
    let promise = this.buffers.get(name);
    if (!promise) {
      promise = fetch(URLS[name])
        .then((response) => response.arrayBuffer())
        .then((data) => context.decodeAudioData(data))
        .catch(() => {
          this.buffers.delete(name);
          return null;
        });
      this.buffers.set(name, promise);
    }
    return promise;
  }

  private wake = (): void => {
    if (
      this.pauses === 0 &&
      this.context &&
      this.context.state !== 'running' &&
      (typeof document === 'undefined' || document.visibilityState !== 'hidden')
    ) {
      void this.context.resume().catch(() => {});
    }
    this.wakeMusic();
  };

  private wakeMusic(): void {
    if (
      !this.musicRequested ||
      !this.enabled ||
      this.pauses > 0 ||
      (typeof document !== 'undefined' && document.visibilityState === 'hidden') ||
      !this.musicTrack.paused
    ) {
      return;
    }
    void this.musicTrack.play().catch(() => {
      // Browser autoplay restrictions are handled by retrying on the next user interaction.
    });
  }

  private onVisibilityChange = (): void => {
    if (document.visibilityState === 'hidden') {
      void this.context?.suspend().catch(() => {});
      this.musicTrack.pause();
    } else {
      this.wake();
    }
  };
}
