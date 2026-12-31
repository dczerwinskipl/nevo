import { describe, expect, it } from 'vitest';

import type { Reservation } from '../read-model';
import { datesStepOf } from './datesStepOf';

const NOW = Date.parse('2099-01-01T12:00:00Z');
const TODAY = '2099-01-01';
const later = new Date(NOW + 60_000).toISOString();
const earlier = new Date(NOW - 60_000).toISOString();

const reservation = (changes: Partial<Reservation> = {}): Reservation => ({
  version: '12345678901234567890123456789012',
  reservationId: 'r',
  hotelId: 'h',
  roomId: 'm',
  roomName: 'A 101',
  start: '2099-01-10',
  end: '2099-01-13',
  status: 'Confirmed',
  confirmBy: null,
  proposal: null,
  ...changes,
});
const proposal = (confirmBy: string) => ({ start: '2099-01-20', end: '2099-01-22', confirmBy });

describe('what "Change dates" can do (N6)', () => {
  it.each([
    ['a confirmed stay that has not ended', reservation(), { kind: 'open' }],
    ['an unconfirmed one whose time runs', reservation({ status: 'Pending', confirmBy: later }), { kind: 'open' }],
    ['a proposal whose time ran out', reservation({ proposal: proposal(earlier) }), { kind: 'open' }],
    ['a proposal that waits', reservation({ proposal: proposal(later) }), { kind: 'not-now' }],
    ['a cancelled one', reservation({ status: 'Cancelled' }), { kind: 'never', why: 'cancelled' }],
    ['a stay that ends today', reservation({ start: '2098-12-30', end: TODAY }), { kind: 'never', why: 'over' }],
    [
      'an unconfirmed one whose time ran out',
      reservation({ status: 'Pending', confirmBy: earlier }),
      { kind: 'never', why: 'ran-out' },
    ],
  ])('%s', (_, given, step) => {
    expect(datesStepOf(given, NOW, TODAY)).toEqual(step);
  });
});
