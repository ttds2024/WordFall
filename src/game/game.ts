import type { Language } from '../i18n';
import type { Difficulty, Theme } from '../settings';
import {
  changedLetter,
  mulberry32,
  pickLetterForDifficulty,
  randomSeed,
  tileSpec,
} from '../core/tiles';
import { PhysicsWorld, type Explosion, type Spell, type Tile } from './physics';
import { drawExplosions, drawTiles, type Blast } from './renderer';
import { maxTilesFor, Spawner, tileRadius } from './spawner';

const STEP_MS = 1000 / 60;
const MAX_FRAME_MS = 250;
const SPAWN_INTERVAL_MS = 900;
/** The most tiles released together: 1 to this many, at random. */
const SPAWN_MAX_BATCH = 2;
const SCAN_DURATION_MS = 1_200;

export interface GameHandlers {
  /** A tile was tapped (a ghost too: it is still on the field then). */
  onTap(tile: Tile): void;
  /** The field was tapped away from any tile. */
  onTapEmpty(): void;
  /** A bomb exploded and destroyed these tiles. */
  onExplode?(destroyed: Tile[]): void;
  /** Magic hat number `hat` touched a tile and gave these tiles new letters. */
  onSpell?(hat: number, changed: Tile[]): void;
  /** Called once per animation frame while running, with the frame time and the play time since the last frame. */
  onFrame?(now: number, elapsed: number): void;
}

/** Runs the falling-letter field on a canvas: spawning, physics, drawing and taps. */
export class Game {
  private readonly ctx: CanvasRenderingContext2D;
  private readonly world: PhysicsWorld;
  private spawner: Spawner;
  private radius: number;
  private last = 0;
  private acc = 0;
  private frame = 0;
  private running = false;
  /** Explosions still being drawn. */
  private blasts: Blast[] = [];
  /** How the tiles look. */
  private theme: Theme = 'halloween';
  /** Letter distribution and (on Easy) vowel colour for the current round. */
  private difficulty: Difficulty = 'medium';
  /** The round's seed, which decides every tile, and the number of the next tile to spawn. */
  private seed = randomSeed();
  private nextSeq = 0;
  private spawningEnabled = true;
  /** Daily Challenge tiles waiting to be released in small, randomized groups. */
  private dailyRefillPending = 0;
  private dailyRefillElapsed = 0;
  private dailyRefillDelay = 0;
  private dailyRefillRandom = mulberry32(0);
  /** How many times magic hats have changed each tile's letter, by the tile's number. */
  private readonly changes = new Map<number, number>();
  private scanElapsed = 0;
  private scanTargets: readonly Tile[] = [];
  private scanActive = false;

  constructor(
    private readonly canvas: HTMLCanvasElement,
    private lang: Language,
    private readonly handlers: GameHandlers,
  ) {
    const ctx = canvas.getContext('2d');
    if (!ctx) throw new Error('Canvas 2D is not supported');
    this.ctx = ctx;
    const { width, height } = this.fitCanvas();
    this.world = new PhysicsWorld(width, height);
    this.radius = tileRadius(width);
    this.spawner = this.newSpawner(maxTilesFor(width, height, this.radius));

    canvas.addEventListener('pointerdown', this.handlePointer);
    new ResizeObserver(this.handleResize).observe(canvas);
  }

  start(): void {
    if (this.running) return;
    this.running = true;
    this.last = performance.now();
    this.frame = requestAnimationFrame(this.tick);
  }

  stop(): void {
    this.running = false;
    cancelAnimationFrame(this.frame);
  }

  /**
   * Empties the field, optionally switching to a new language's letters. The tiles to come follow
   * `seed`: against another player both get the same one, so they see the same letters in the
   * same order.
   */
  reset(
    lang: Language = this.lang,
    seed: number = randomSeed(),
    difficulty: Difficulty = this.difficulty,
    prefilled = false,
  ): void {
    this.lang = lang;
    this.difficulty = difficulty;
    this.seed = seed;
    this.nextSeq = 0;
    this.spawningEnabled = !prefilled;
    this.dailyRefillPending = 0;
    this.dailyRefillElapsed = 0;
    this.dailyRefillDelay = 0;
    this.dailyRefillRandom = mulberry32((seed ^ 0x6d2b79f5) >>> 0);
    this.changes.clear();
    this.acc = 0;
    this.scanElapsed = 0;
    this.scanTargets = [];
    this.scanActive = false;
    this.spawner = this.newSpawner(this.spawner.maxTiles);
    for (const tile of this.world.all()) this.world.remove(tile);
    this.blasts = [];
    if (prefilled) this.populateDailyField();
    this.draw();
  }

  /** Briefly scans the field and highlights the opponent's currently selected tiles. */
  scanOpponent(targets: readonly Tile[]): boolean {
    if (targets.length === 0) return false;
    this.scanTargets = [...targets];
    this.scanElapsed = 0;
    this.scanActive = true;
    this.draw();
    return true;
  }

  setTheme(theme: Theme): void {
    this.theme = theme;
    this.draw();
  }

  /** The tiles on the field. */
  tiles(): Tile[] {
    return this.world.all();
  }

  /** The tiles on the field with these numbers (those still there). */
  tilesBySeq(seqs: readonly number[]): Tile[] {
    const wanted = new Set(seqs);
    return this.world.all().filter((tile) => wanted.has(tile.seq));
  }

  removeTiles(tiles: readonly Tile[]): void {
    for (const tile of tiles) this.world.remove(tile);
  }

  /** Puts shield-protected tiles back after the physics engine has processed an explosion. */
  restoreTiles(tiles: readonly Tile[]): void {
    for (const tile of tiles) this.world.restore(tile);
    this.draw();
  }

  /** Queues deterministic Daily Challenge tiles for staggered, randomized release. */
  addTiles(count: number): void {
    if (!Number.isFinite(count) || count <= 0) return;
    this.dailyRefillPending += Math.floor(count);
    // The first new letter does not appear immediately after the word is submitted.
    if (this.dailyRefillDelay <= 0) {
      this.dailyRefillElapsed = 0;
      this.dailyRefillDelay = 350 + this.dailyRefillRandom() * 650;
    }
  }

  /** Releases only 1–2 queued letters at a time, with a randomized pause between groups. */
  private spawnDailyRefill(ms: number): void {
    if (this.dailyRefillPending <= 0) return;
    this.dailyRefillElapsed += ms;
    if (this.dailyRefillElapsed < this.dailyRefillDelay) return;

    const batch = Math.min(
      this.dailyRefillPending,
      1 + Math.floor(this.dailyRefillRandom() * 2),
    );
    this.spawnTiles(batch);
    this.dailyRefillPending -= batch;
    this.dailyRefillElapsed = 0;
    this.dailyRefillDelay = 450 + this.dailyRefillRandom() * 900;
  }

  /** Spawns the next deterministic letters above the field. */
  private spawnTiles(count: number): void {
    const { width } = this.world.size;
    const r = this.radius;
    const placed: { x: number; y: number }[] = [];
    for (let i = 0; i < count; i++) {
      const seq = this.nextSeq++;
      const spec = tileSpec(this.seed, seq, this.lang, this.difficulty);
      const x = r + spec.x * Math.max(0, width - 2 * r);
      let y = -r;
      while (placed.some((p) => p.y === y && Math.abs(p.x - x) < r * 2.2)) y -= r * 2.2;
      placed.push({ x, y });
      this.world.spawn(this.letterOf(seq), x, y, r, spec.kind, seq);
    }
    this.draw();
  }

  /** Pops a manually defused bomb with a short squash-and-fade animation. */
  popTile(tile: Tile): void {
    const { x, y } = tile.body.position;
    const radius = tile.body.circleRadius ?? this.radius;
    this.blasts.push({ x, y, radius, start: performance.now(), pop: true });
    this.world.remove(tile);
    this.draw();
  }

  /**
   * Gives the tiles with these numbers their next letters, as a magic hat does. Online the other
   * player's hats do this too; a tile still to fall here enters with its changed letter.
   */
  changeLetters(seqs: readonly number[]): void {
    for (const seq of seqs) this.changes.set(seq, (this.changes.get(seq) ?? 0) + 1);
    for (const tile of this.tilesBySeq(seqs)) tile.letter = this.letterOf(tile.seq);
  }

  private letterOf(seq: number): string {
    return changedLetter(this.seed, seq, this.lang, this.changes.get(seq) ?? 0, this.difficulty);
  }

  private showSpell(spell: Spell, now: number): void {
    this.blasts.push({ x: spell.x, y: spell.y, radius: spell.radius, start: now, magic: true });
    this.changeLetters(spell.touched.map((tile) => tile.seq));
    this.handlers.onSpell?.(spell.hat.seq, spell.touched);
  }

  private showExplosion(explosion: Explosion, now: number): void {
    this.blasts.push({ x: explosion.x, y: explosion.y, radius: explosion.radius, start: now });
    if (explosion.destroyed.length > 0) this.handlers.onExplode?.(explosion.destroyed);
  }

  private readonly tick = (now: number): void => {
    const elapsed = Math.min(now - this.last, MAX_FRAME_MS);
    this.acc += elapsed;
    this.last = now;
    while (this.acc >= STEP_MS) {
      this.acc -= STEP_MS;
      this.spawnDue(STEP_MS);
      this.spawnDailyRefill(STEP_MS);
      for (const explosion of this.world.step(STEP_MS)) this.showExplosion(explosion, now);
      for (const spell of this.world.takeSpells()) this.showSpell(spell, now);
    }
    this.handlers.onFrame?.(now, elapsed);
    this.updateScan(elapsed);
    this.draw();
    if (this.running) this.frame = requestAnimationFrame(this.tick);
  };

  /** A spawner for a new round; the group sizes follow from the round's seed. */
  private newSpawner(maxTiles: number): Spawner {
    const random = mulberry32((this.seed ^ 0x5bd1e995) >>> 0);
    return new Spawner(SPAWN_INTERVAL_MS, maxTiles, SPAWN_MAX_BATCH, random);
  }

  private spawnDue(ms: number): void {
    if (!this.spawningEnabled) return;
    const due = this.spawner.update(ms, this.world.count);
    const { width } = this.world.size;
    const r = this.radius;
    // Tiles of one group enter side by side; one that would overlap another starts a row higher.
    const placed: { x: number; y: number }[] = [];
    for (let i = 0; i < due; i++) {
      const seq = this.nextSeq++;
      const spec = tileSpec(this.seed, seq, this.lang, this.difficulty);
      const x = r + spec.x * Math.max(0, width - 2 * r);
      let y = -r;
      while (placed.some((p) => p.y === y && Math.abs(p.x - x) < r * 2.2)) y -= r * 2.2;
      placed.push({ x, y });
      this.world.spawn(this.letterOf(seq), x, y, r, spec.kind, seq);
    }
  }

  /** Creates the same dense, pre-filled field for every player using the daily seed. */
  private populateDailyField(): void {
    const { width, height } = this.world.size;
    // Keep the same 6×7 logical tile layout on every screen size; only positions scale.
    const columns = 6;
    const rows = 7;
    const count = columns * rows;
    const random = mulberry32((this.seed ^ 0x4d595df4) >>> 0);
    for (let seq = 0; seq < count; seq++) {
      const spec = tileSpec(this.seed, seq, this.lang, this.difficulty);
      const kind =
        spec.letter && (spec.kind === 'double' || spec.kind === 'golden') ? spec.kind : 'pumpkin';
      const letter = spec.letter || pickLetterForDifficulty(this.lang, this.difficulty, random);
      const column = seq % columns;
      const row = Math.floor(seq / columns);
      const cellWidth = width / columns;
      const cellHeight = height / rows;
      const jitterX = (random() - 0.5) * 0.22;
      const jitterY = (random() - 0.5) * this.radius * 0.25;
      const rawX = (column + 0.5 + jitterX) * cellWidth;
      const rawY = (row + 0.5) * cellHeight + jitterY;
      const x = Math.max(this.radius, Math.min(width - this.radius, rawX));
      const y = Math.max(this.radius, Math.min(height - this.radius, rawY));
      this.world.spawn(letter, x, y, this.radius, kind, seq);
    }
    this.nextSeq = count;
  }

  private draw(): void {
    const { width, height } = this.world.size;
    const dpr = window.devicePixelRatio || 1;
    this.ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    this.ctx.clearRect(0, 0, width, height);
    drawTiles(this.ctx, this.world.all(), this.theme, this.difficulty, this.lang);
    this.blasts = drawExplosions(this.ctx, this.blasts, performance.now(), this.theme);
    this.drawScan(width, height);
  }

  private updateScan(elapsed: number): void {
    if (!this.scanActive) return;
    this.scanElapsed += elapsed;
    if (this.scanElapsed >= SCAN_DURATION_MS) {
      this.scanActive = false;
      this.scanTargets = [];
    }
  }

  /** A luminous sweep line and rings make the scan readable without a flying character. */
  private drawScan(width: number, height: number): void {
    if (!this.scanActive) return;
    const progress = Math.min(1, this.scanElapsed / SCAN_DURATION_MS);
    const x = progress * width;
    this.ctx.save();
    const gradient = this.ctx.createLinearGradient(x - 24, 0, x + 24, 0);
    gradient.addColorStop(0, 'rgba(125, 255, 190, 0)');
    gradient.addColorStop(0.5, 'rgba(125, 255, 190, 0.24)');
    gradient.addColorStop(1, 'rgba(125, 255, 190, 0)');
    this.ctx.fillStyle = gradient;
    this.ctx.fillRect(x - 24, 0, 48, height);
    this.ctx.shadowColor = '#7dffbe';
    this.ctx.shadowBlur = 14;
    this.ctx.strokeStyle = 'rgba(125, 255, 190, 0.9)';
    this.ctx.lineWidth = 2;
    this.ctx.beginPath();
    this.ctx.moveTo(x, 0);
    this.ctx.lineTo(x, height);
    this.ctx.stroke();
    this.ctx.shadowBlur = 0;
    for (const tile of this.scanTargets) {
      if (!this.world.all().includes(tile)) continue;
      const { x: tx, y: ty } = tile.body.position;
      const radius = tile.body.circleRadius ?? this.radius;
      this.ctx.strokeStyle = 'rgba(183, 255, 84, 0.95)';
      this.ctx.lineWidth = 3;
      this.ctx.beginPath();
      this.ctx.arc(tx, ty, radius * 1.16, 0, Math.PI * 2);
      this.ctx.stroke();
    }
    this.ctx.restore();
  }

  private readonly handlePointer = (e: PointerEvent): void => {
    if (!this.running) return;
    const rect = this.canvas.getBoundingClientRect();
    const tile = this.world.tileAt(e.clientX - rect.left, e.clientY - rect.top, this.radius * 0.25);
    if (tile) this.handlers.onTap(tile);
    else this.handlers.onTapEmpty();
  };

  private readonly handleResize = (): void => {
    const { width, height } = this.fitCanvas();
    this.world.resize(width, height);
    this.spawner.maxTiles = maxTilesFor(width, height, this.radius);
    this.draw();
  };

  /** Matches the canvas backing store to its CSS size and pixel ratio. */
  private fitCanvas(): { width: number; height: number } {
    const width = this.canvas.clientWidth;
    const height = this.canvas.clientHeight;
    const dpr = window.devicePixelRatio || 1;
    this.canvas.width = Math.round(width * dpr);
    this.canvas.height = Math.round(height * dpr);
    return { width, height };
  }
}
