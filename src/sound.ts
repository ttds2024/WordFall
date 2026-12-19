import clickedUrl from './audio/clicked.mp3';
import successUrl from './audio/success.mp3';
import purchaseUrl from './audio/purchase.mp3';
import popUrl from './audio/pop.mp3';
import epicMusicUrl from './audio/epic.mp3';
import backMusicUrl from './audio/back.mp3';

export type SoundName = 'clicked' | 'success' | 'purchase' | 'pop';

const URLS: Record<SoundName, string> = {
  clicked: clickedUrl,
  success: successUrl,
  purchase: purchaseUrl,
  pop: popUrl,
};

/**
 * Game sound effects use Web Audio so they start promptly on phones. Audio is decoded on first
 * use; a failed sound stays silent. Background tracks alternate when each track finishes.
 */
export class Sounds {
  /** Off means silent; set from Settings. */
  enabled = true;
  private context: AudioContext | undefined;
  private readonly buffers = new Map<SoundName, Promise<AudioBuffer | undefined>>();
  private readonly musicTracks = [new Audio(epicMusicUrl), new Audio(backMusicUrl)];
  private currentMusicTrack = 0;

  constructor() {
    for (const track of this.musicTracks) {
      track.loop = false;
      track.preload = 'auto';
      track.addEventListener('ended', () => {
        if (track !== this.musicTracks[this.currentMusicTrack] || !this.enabled) return;
        this.currentMusicTrack = (this.currentMusicTrack + 1) % this.musicTracks.length;
        this.startMusic();
      });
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
