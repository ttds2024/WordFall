import clickedUrl from './audio/clicked.mp3';
import successUrl from './audio/success.mp3';
import purchaseUrl from './audio/purchase.mp3';
import epicMusicUrl from './audio/epic.mp3';
import backMusicUrl from './audio/back.mp3';

export type SoundName = 'clicked' | 'success' | 'purchase';

const URLS: Record<SoundName, string> = {
  clicked: clickedUrl,
  success: successUrl,
  purchase: purchaseUrl,
};

const LATE_MS = 400;

/**
 * Sound effects use one Web Audio context. All short effects are fetched and decoded up front,
 * so normal gameplay sounds start immediately instead of waiting for the first decode.
 */
export class Sounds {
  /** Off means silent; set from Settings. */
  enabled = true;
  private context: AudioContext | null = null;
  private readonly buffers = new Map<SoundName, Promise<AudioBuffer | null>>();
  private pauses = 0;
  private readonly musicTracks = [new Audio(epicMusicUrl), new Audio(backMusicUrl)];
  private currentMusicTrack = 0;

  constructor() {
    // Prepare effects before the player needs them. The context remains suspended until a gesture.
    this.audio();

    for (const track of this.musicTracks) {
      track.loop = false;
      track.preload = 'auto';
      track.addEventListener('ended', () => {
        if (track !== this.musicTracks[this.currentMusicTrack] || !this.enabled) return;
        this.currentMusicTrack = (this.currentMusicTrack + 1) % this.musicTracks.length;
        this.startMusic();
      });
    }

    if (typeof document !== 'undefined') {
      for (const type of ['pointerdown', 'touchend', 'click', 'keydown']) {
        document.addEventListener(type, this.wake, { capture: true, passive: true });
      }
      document.addEventListener('visibilitychange', this.onVisibilityChange);
    }
  }

  /** Starts the current background track; the next track starts automatically when it ends. */
  startMusic(): void {
    if (!this.enabled) return;
    const track = this.musicTracks[this.currentMusicTrack];
    if (!track || !track.paused) return;
    void track.play().catch(() => {
      // Autoplay restrictions are handled by retrying on the next user interaction.
    });
  }

  /** Stops background music immediately and resets both tracks for the next round. */
  stopMusic(): void {
    for (const track of this.musicTracks) {
      track.pause();
      track.currentTime = 0;
    }
    this.currentMusicTrack = 0;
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
   * Temporarily suspends effects, for example while a rewarded ad plays its own audio.
   * The returned function resumes effects and is safe to call more than once.
   */
  pauseSound(): () => void {
    this.pauses++;
    this.context?.suspend().catch(() => {});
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
  };

  private onVisibilityChange = (): void => {
    if (document.visibilityState === 'hidden') {
      void this.context?.suspend().catch(() => {});
    } else {
      this.wake();
    }
  };
}
