import { describe, expect, it } from 'vitest';

import { refusalOf } from './reservationRefusal';

describe('reservationRefusal', () => {
  it.each([
    [{ kind: 'done' as const, version: 'v2' }, 'done'],
    [{ kind: 'forbidden' as const }, 'forbidden'],
    [{ kind: 'conflict' as const }, 'changed'],
    [{ kind: 'gone' as const }, 'changed'],
    [{ kind: 'too-old' as const }, 'failed'],
    [{ kind: 'unknown' as const }, 'failed'],
    [{ kind: 'refused' as const, code: 'hold.expired' }, 'expired'],
    [{ kind: 'refused' as const, code: 'reservation.cancelled' }, 'changed'],
    [{ kind: 'refused' as const, code: 'reservation.not-waiting' }, 'changed'],
    [{ kind: 'refused' as const, code: 'room.not-available' }, 'refused'],
    [{ kind: 'refused' as const, code: 'room.unknown' }, 'refused'],
    [{ kind: 'refused' as const, code: 'room.inactive' }, 'refused'],
    [{ kind: 'refused' as const, code: 'reservation.period-not-in-future' }, 'late'],
    [{ kind: 'refused' as const, code: 'other.code' }, 'failed'],
  ])('maps %o to %s', (answer, expected) => {
    expect(refusalOf(answer)).toBe(expected);
  });
});
