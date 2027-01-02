/** What the clock of the server says minus what the clock of this device says, in ms. */
let offset = 0;

/**
 * Takes the time of the server from the access token that has just arrived (`iat`, in seconds). A wrong clock on the
 * device would otherwise make every identity look too old or not yet valid.
 */
export function correctClock(accessToken: string, now = Date.now()) {
  try {
    const payload = accessToken.split('.')[1]!.replace(/-/g, '+').replace(/_/g, '/');
    const { iat } = JSON.parse(atob(payload)) as { iat?: unknown };
    offset = typeof iat === 'number' ? iat * 1000 - now : 0;
  } catch {
    offset = 0;
  }
}

/** UUIDv7: 48 bits of the corrected time, and the variant and 74 random bits of a random UUID. */
export function operationId(now = Date.now()) {
  const time = Math.max(0, Math.round(now + offset))
    .toString(16)
    .padStart(12, '0');

  return `${time.slice(0, 8)}-${time.slice(8)}-7${crypto.randomUUID().slice(15)}`;
}
