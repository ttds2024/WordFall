const STORAGE_KEY = 'wordfall.playerId';

/** Stable guest identity for this browser profile; it is not an authenticated account ID. */
export function getPlayerId(): string {
  try {
    const existing = window.localStorage.getItem(STORAGE_KEY);
    if (
      existing &&
      /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(existing)
    ) {
      return existing;
    }

    const id = crypto.randomUUID();
    window.localStorage.setItem(STORAGE_KEY, id);
    return id;
  } catch {
    return crypto.randomUUID();
  }
}
