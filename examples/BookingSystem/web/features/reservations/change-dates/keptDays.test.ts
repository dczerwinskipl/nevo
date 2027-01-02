import { describe, expect, it } from 'vitest';

import { keptDaysOf } from './keptDays';

describe('keptDaysOf', () => {
  it('reads valid kept days with version and hotelId', () => {
    const result = keptDaysOf({
      arrival: '2099-01-13',
      departure: '2099-01-16',
      version: 'v-1',
      hotelId: 'hotel-1',
    });

    expect(result?.arrival.toString()).toBe('2099-01-13');
    expect(result?.departure.toString()).toBe('2099-01-16');
    expect(result?.version).toBe('v-1');
    expect(result?.hotelId).toBe('hotel-1');
  });

  it.each([
    undefined,
    null,
    'bad',
    {},
    { arrival: '2099-01-13', departure: '2099-01-16', version: 'v-1' },
    { arrival: 'not-a-date', departure: '2099-01-16', version: 'v-1', hotelId: 'h' },
  ])('returns undefined for invalid kept value %o', (value) => {
    expect(keptDaysOf(value)).toBeUndefined();
  });
});
