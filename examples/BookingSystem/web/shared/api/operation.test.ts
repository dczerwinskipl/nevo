import { afterEach, describe, expect, it } from 'vitest';

import { correctClock, operationId } from './operation';

const NOW = Date.UTC(2027, 0, 1, 12);
const token = (claims: object) => `head.${btoa(JSON.stringify(claims))}.signature`;
const timeOf = (id: string) => Number.parseInt(id.replace(/-/g, '').slice(0, 12), 16);

describe('the identity of an operation', () => {
  afterEach(() => correctClock('', NOW));

  it('is a UUIDv7 with the time it was made at', () => {
    const id = operationId(NOW);

    expect(id).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
    expect(timeOf(id)).toBe(NOW);
    expect(operationId(NOW)).not.toBe(id);
  });

  it.each([-26, 26])('takes the time of the server from the token when the clock here is %i hours off', (hours) => {
    const here = NOW + hours * 3_600_000;

    correctClock(token({ iat: NOW / 1000 }), here);

    expect(timeOf(operationId(here + 5000))).toBe(NOW + 5000);
  });

  it.each(['not a token', token({}), token({ iat: 'soon' })])('keeps the clock of the device with %s', (given) => {
    correctClock(given, NOW);

    expect(timeOf(operationId(NOW))).toBe(NOW);
  });
});
