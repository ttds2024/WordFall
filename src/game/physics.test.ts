import { describe, expect, it } from 'vitest';
import {
  BLAST_RADII,
  GHOST_RADII_PER_S,
  JOKER_RADII_PER_S,
  PhysicsWorld,
  type Explosion,
} from './physics';

const STEP = 1000 / 60;

function run(world: PhysicsWorld, seconds: number) {
  for (let i = 0; i < seconds * 60; i++) world.step(STEP);
}

describe('PhysicsWorld', () => {
  it('drops a tile onto the floor', () => {
    const world = new PhysicsWorld(400, 600);
    const tile = world.spawn('A', 200, -30, 30);
    run(world, 4);
    expect(tile.body.position.y).toBeGreaterThan(560);
    expect(tile.body.position.y).toBeLessThanOrEqual(571);
  });

  it('piles tiles up instead of overlapping', () => {
    const world = new PhysicsWorld(100, 600);
    const tiles = [0, 1, 2].map((i) => world.spawn('A', 50, -30 - i * 70, 30));
    run(world, 6);
    const ys = tiles.map((t) => t.body.position.y).sort((a, b) => a - b);
    expect(ys[1]! - ys[0]!).toBeGreaterThan(40);
    expect(ys[2]! - ys[1]!).toBeGreaterThan(40);
  });

  it('keeps tiles between the walls', () => {
    const world = new PhysicsWorld(300, 600);
    const tiles = Array.from({ length: 20 }, (_, i) => world.spawn('A', 20 + i * 13, -40 * i, 20));
    run(world, 8);
    for (const tile of tiles) {
      expect(tile.body.position.x).toBeGreaterThan(0);
      expect(tile.body.position.x).toBeLessThan(300);
    }
  });

  it('finds the tile under a point, with slop', () => {
    const world = new PhysicsWorld(400, 600);
    const tile = world.spawn('Q', 100, 100, 30);
    expect(world.tileAt(110, 110)).toBe(tile);
    expect(world.tileAt(100, 135)).toBeUndefined();
    expect(world.tileAt(100, 135, 8)).toBe(tile);
  });

  it('removes tiles', () => {
    const world = new PhysicsWorld(400, 600);
    const tile = world.spawn('A', 100, 100, 30);
    world.remove(tile);
    expect(world.count).toBe(0);
    expect(world.tileAt(100, 100)).toBeUndefined();
  });

  it('moves tiles back inside after shrinking', () => {
    const world = new PhysicsWorld(400, 600);
    const tile = world.spawn('A', 380, 100, 20);
    world.resize(200, 600);
    expect(tile.body.position.x).toBeLessThanOrEqual(180);
  });
});

describe('tile kinds', () => {
  it('spawns pumpkins by default and other kinds on request', () => {
    const world = new PhysicsWorld(400, 600);
    expect(world.spawn('A', 100, 100, 30).kind).toBe('pumpkin');
    expect(world.spawn('', 200, 100, 30, 'bomb').kind).toBe('bomb');
    expect(world.spawn('C', 300, 100, 30, 'double').kind).toBe('double');
  });
});

describe('bombs', () => {
  /** Steps until something explodes, for up to `seconds`. */
  function runUntilBoom(world: PhysicsWorld, seconds: number): Explosion[] {
    for (let i = 0; i < seconds * 60; i++) {
      const explosions = world.step(STEP);
      if (explosions.length > 0) return explosions;
    }
    return [];
  }

  it('explode on hitting the floor', () => {
    const world = new PhysicsWorld(400, 600);
    const bomb = world.spawn('', 200, -30, 30, 'bomb');
    const [boom] = runUntilBoom(world, 4);
    expect(boom).toBeDefined();
    expect(boom!.y).toBeGreaterThan(500);
    expect(boom!.radius).toBe(30 * BLAST_RADII);
    expect(world.all()).not.toContain(bomb);
  });

  it('destroy nearby tiles and push farther ones away', () => {
    const world = new PhysicsWorld(800, 600);
    const near = world.spawn('A', 340, 570, 30);
    const alsoNear = world.spawn('B', 460, 570, 30);
    const far = world.spawn('C', 530, 570, 30);
    const away = world.spawn('D', 50, 570, 30);
    run(world, 1);
    world.spawn('', 400, 400, 30, 'bomb');
    const [boom] = runUntilBoom(world, 3);
    expect(boom!.destroyed).toEqual(expect.arrayContaining([near, alsoNear]));
    expect(boom!.destroyed).toHaveLength(2);
    expect(world.all()).toEqual(expect.arrayContaining([far, away]));
    expect(far.body.velocity.x).toBeGreaterThan(0);
    expect(world.count).toBe(2);
  });

  it('explode when landing on a tile', () => {
    const world = new PhysicsWorld(100, 600);
    const below = world.spawn('A', 50, 570, 30);
    run(world, 1);
    world.spawn('', 50, 300, 30, 'bomb');
    const [boom] = runUntilBoom(world, 3);
    expect(boom!.destroyed).toEqual([below]);
    expect(world.count).toBe(0);
  });
});

describe('ghost pumpkins', () => {
  it('drift down through other tiles and the floor, moving nothing, and then are gone', () => {
    const world = new PhysicsWorld(100, 600);
    const below = world.spawn('A', 50, 570, 30);
    run(world, 1);
    const resting = { ...below.body.position };
    const ghost = world.spawn('B', 50, -30, 30, 'ghost');

    run(world, 3);
    expect(ghost.body.position.x).toBe(50);
    expect(ghost.body.position.y).toBeCloseTo(-30 + 3 * 30 * GHOST_RADII_PER_S, 0);
    run(world, 3.5);
    expect(world.all()).toEqual([below]);
    expect(below.body.position.x).toBeCloseTo(resting.x, 3);
    expect(below.body.position.y).toBeCloseTo(resting.y, 3);
  });

  it('do not set bombs off and are untouched by blasts', () => {
    const world = new PhysicsWorld(400, 600);
    const bomb = world.spawn('', 200, 300, 30, 'bomb');
    const ghost = world.spawn('A', 200, 300, 30, 'ghost');
    expect(world.step(1000 / 60)).toEqual([]);
    expect(world.explode(bomb).destroyed).toEqual([]);
    expect(world.all()).toEqual([ghost]);
  });

  it('are tapped before a tile they are passing through', () => {
    const world = new PhysicsWorld(400, 600);
    const tile = world.spawn('A', 200, 300, 30);
    const ghost = world.spawn('B', 220, 300, 30, 'ghost');
    expect(world.tileAt(202, 300)).toBe(ghost);
    expect(world.tileAt(175, 300)).toBe(tile);
  });
});

describe('green pumpkins', () => {
  it('only explode when told to, taking the tiles around them', () => {
    const world = new PhysicsWorld(400, 600);
    const green = world.spawn('A', 200, 570, 30, 'green');
    const near = world.spawn('B', 260, 570, 30);
    const far = world.spawn('C', 40, 570, 30);
    run(world, 2);
    expect(world.all()).toContain(green);

    const explosion = world.explode(green);
    expect(explosion.destroyed).toEqual([near]);
    expect(world.all()).toEqual([far]);
  });
});

describe('magic hats', () => {
  it('wait on the floor until a tile touches them, then reach the letters around', () => {
    const world = new PhysicsWorld(600, 600);
    const hat = world.spawn('', 300, 500, 30, 'hat');
    run(world, 2);
    expect(world.takeSpells()).toEqual([]);
    expect(world.all()).toEqual([hat]);

    const near = world.spawn('A', 250, 570, 30);
    const double = world.spawn('B', 350, 570, 30, 'double');
    const far = world.spawn('C', 560, 570, 30);
    const star = world.spawn('★', 300, 440, 30, 'joker');
    const ghost = world.spawn('D', 300, 560, 30, 'ghost');
    const touching = world.spawn('E', 300, 500, 30, 'green');
    world.step(STEP);

    const spells = world.takeSpells();
    expect(spells).toHaveLength(1);
    expect(spells[0]!.hat).toBe(hat);
    expect(spells[0]!.touched.sort((a, b) => a.id - b.id)).toEqual([near, double, touching]);
    expect(world.all()).toEqual([near, double, far, star, ghost, touching]);
    expect(world.takeSpells()).toEqual([]);
  });

  it('are destroyed by a bomb that hits them, casting nothing', () => {
    const world = new PhysicsWorld(400, 600);
    world.spawn('', 200, 570, 30, 'hat');
    world.spawn('', 200, 400, 30, 'bomb');
    const blasts: Explosion[] = [];
    for (let i = 0; i < 120; i++) blasts.push(...world.step(STEP));
    expect(blasts).toHaveLength(1);
    expect(world.takeSpells()).toEqual([]);
    expect(world.all()).toEqual([]);
  });
});


describe('falling jokers', () => {
  it('drift through other tiles and the floor at half ghost speed, then disappear', () => {
    const world = new PhysicsWorld(100, 600);
    const below = world.spawn('A', 50, 570, 30);
    run(world, 1);
    const resting = { ...below.body.position };
    const joker = world.spawn('★', 50, -30, 30, 'joker');

    run(world, 3);
    expect(joker.body.position.x).toBe(50);
    expect(joker.body.position.y).toBeCloseTo(-30 + 3 * 30 * JOKER_RADII_PER_S, 0);
    expect(joker.body.position.y).toBeLessThan(-30 + 3 * 30 * GHOST_RADII_PER_S);
    expect(below.body.position.x).toBeCloseTo(resting.x, 3);
    expect(below.body.position.y).toBeCloseTo(resting.y, 3);

    run(world, 10);
    expect(world.all()).toEqual([below]);
  });

  it('can be tapped while passing through a letter tile and is unaffected by blasts', () => {
    const world = new PhysicsWorld(400, 600);
    const tile = world.spawn('A', 200, 300, 30);
    const joker = world.spawn('★', 220, 300, 30, 'joker');
    expect(world.tileAt(202, 300)).toBe(joker);
    expect(world.explode(world.spawn('', 200, 300, 30, 'bomb')).destroyed).toEqual([tile]);
    expect(world.all()).toContain(joker);
    expect(world.all()).not.toContain(tile);
  });
});
