import type { Language } from '../i18n';

/**
 * Messages between the game and the multiplayer server (server/WordFall.Server), as JSON text
 * frames over one WebSocket. Tiles are named by their number in the round (Tile.seq); `null` in
 * a word's tiles is a star from the player's stock.
 */
export type ClientMessage =
  /** First frame on every connection; the server validates this JWT before joining the lobby. */
  | { type: 'auth'; accessToken: string }
  /** Play the next player who asks for the same language. */
  | {
      type: 'quick';
      lang: Language;
      name: string;
      avatar?: string;
    }
  /** Open a private room; the server answers with its code. */
  | {
      type: 'create';
      lang: Language;
      name: string;
      avatar?: string;
    }
  /** Join a private room by its code. */
  | {
      type: 'join';
      code: string;
      lang: Language;
      name: string;
      avatar?: string;
    }
  /** The tiles in the word being built, shown to the other player. */
  | { type: 'pick'; tiles: number[] }
  /** Take a star from the field into the stock. */
  | { type: 'star'; tile: number }
  /** Magic hat number `hat` touched a tile on this field and changed these tiles' letters. */
  | { type: 'hat'; hat: number; tiles: number[] }
  /** Claim a word: `word` is the dictionary word it spells (a star filled in). */
  | { type: 'word'; id: number; tiles: (number | null)[]; word: string }
  | { type: 'leave' };

export type Side = 'you' | 'opponent';

export type ServerMessage =
  /** In the quick-match queue. */
  | { type: 'waiting' }
  /** A private room is open; the other player joins with this code. */
  | { type: 'room'; code: string }
  /** The round starts now. */
  | {
      type: 'start';
      seed: number;
      lang: Language;
      durationMs: number;
      opponent: string;
      opponentAvatar?: string;
      stars: number;
    }
  /** The other player's word being built. */
  | { type: 'pick'; tiles: number[] }
  /** Someone took a star; `stars` is your stock. */
  | { type: 'star'; by: Side; tile: number; stars: number }
  /** The other player's magic hat changed these tiles' letters (each to its next one). */
  | { type: 'hat'; tiles: number[] }
  /** Someone scored a word. `id` echoes your claim when it was yours. */
  | {
      type: 'claimed';
      by: Side;
      id?: number;
      word: string;
      tiles: number[];
      points: number;
      bonusPoints: number;
      you: number;
      opponent: number;
      stars: number;
    }
  /** Your claim (a word, or a star when `id` is absent) was refused. */
  | { type: 'rejected'; id?: number; reason: RejectReason }
  /** The round is over. */
  | {
      type: 'end';
      you: number;
      opponent: number;
      reason: 'time' | 'left';
      rating: number;
      ratingChange: number;
    }
  | { type: 'error'; reason: ErrorReason };

/** taken: the other player got there first; used: already found; full: joker stock limit reached. */
export type RejectReason = 'taken' | 'used' | 'invalid' | 'full';
/** noRoom: no room; language: wrong language; provider: room belongs to another identity provider;
 * alreadyInMatch: this provider-scoped account is already in an active match. */
export type ErrorReason = 'noRoom' | 'language' | 'provider' | 'badRequest' | 'unauthorized' | 'ratingUnavailable' | 'selfMatch' | 'alreadyInMatch';

/** Codes of private rooms: 4 letters, without look-alikes (no I, L, O). */
export const ROOM_CODE = /^[A-HJKMNP-Z]{4}$/;

/** Upper-cases and trims a typed room code. */
export function normalizeCode(text: string): string {
  return text.trim().toUpperCase();
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isInteger(value: unknown, min = 0, max = Number.MAX_SAFE_INTEGER): value is number {
  return typeof value === 'number' && Number.isInteger(value) && value >= min && value <= max;
}

function isTileList(value: unknown): value is number[] {
  return Array.isArray(value) && value.length <= 512 && value.every((tile) => isInteger(tile));
}

function isOptionalId(value: unknown): boolean {
  return value === undefined || isInteger(value);
}

function isSafeAvatarUrl(value: unknown): value is string {
  if (typeof value !== 'string' || value.length > 2048) return false;
  try {
    const url = new URL(value);
    const host = url.hostname.toLowerCase();
    return url.protocol === 'https:' &&
      (host.endsWith('.userapi.com') || host.endsWith('.vkuserphoto.ru') || host === 'vk.com' || host.endsWith('.vk.com'));
  } catch { return false; }
}

/** Runtime validation for untrusted server frames. */
export function isServerMessage(value: unknown): value is ServerMessage {
  if (!isRecord(value) || typeof value.type !== 'string') return false;

  switch (value.type) {
    case 'waiting':
      return true;
    case 'room':
      return typeof value.code === 'string' && ROOM_CODE.test(value.code);
    case 'start':
      return (
        isInteger(value.seed, 0, 0xffff_ffff) &&
        (value.lang === 'en' || value.lang === 'ru') &&
        isInteger(value.durationMs, 1, 3_600_000) &&
        typeof value.opponent === 'string' &&
        value.opponent.length <= 80 &&
        (value.opponentAvatar === undefined || isSafeAvatarUrl(value.opponentAvatar)) &&
        isInteger(value.stars, 0, 5)
      );
    case 'pick':
    case 'hat':
      return isTileList(value.tiles);
    case 'star':
      return (
        (value.by === 'you' || value.by === 'opponent') &&
        isInteger(value.tile) &&
        isInteger(value.stars, 0, 5)
      );
    case 'claimed':
      return (
        (value.by === 'you' || value.by === 'opponent') &&
        isOptionalId(value.id) &&
        typeof value.word === 'string' &&
        value.word.length > 0 &&
        value.word.length <= 64 &&
        isTileList(value.tiles) &&
        isInteger(value.points) &&
        isInteger(value.bonusPoints) &&
        value.bonusPoints <= value.points &&
        isInteger(value.you) &&
        isInteger(value.opponent) &&
        isInteger(value.stars, 0, 5)
      );
    case 'rejected':
      return (
        isOptionalId(value.id) &&
        (value.reason === 'taken' ||
          value.reason === 'used' ||
          value.reason === 'invalid' ||
          value.reason === 'full')
      );
    case 'end':
      return (
        isInteger(value.you) &&
        isInteger(value.opponent) &&
        (value.reason === 'time' || value.reason === 'left') &&
        Number.isInteger(value.rating) &&
        Number.isInteger(value.ratingChange)
      );
    case 'error':
      return (
        value.reason === 'noRoom' ||
        value.reason === 'language' ||
        value.reason === 'provider' ||
        value.reason === 'badRequest' ||
        value.reason === 'unauthorized' ||
        value.reason === 'ratingUnavailable' ||
        value.reason === 'selfMatch' ||
        value.reason === 'alreadyInMatch'
      );
    default:
      return false;
  }
}

/** Parses a server frame; malformed or unknown message shapes are ignored. */
export function parseServerMessage(text: string): ServerMessage | undefined {
  try {
    const value: unknown = JSON.parse(text);
    return isServerMessage(value) ? value : undefined;
  } catch {
    return undefined;
  }
}
