import { describe, expect, it } from 'vitest';

import { rowsOnce } from './rows';
import { confirmByOf, leftText, stateOf } from './state';
import type { Reservation } from './types';

const AT = '2027-01-05T12:00:00Z';
const END = Date.parse(AT);

const reservation = (changes: Partial<Reservation> = {}): Reservation => ({
  version: '12345678901234567890123456789012',
  reservationId: 'r1',
  hotelId: 'h',
  roomId: 'room',
  roomName: 'A 101',
  start: '2027-02-01',
  end: '2027-02-03',
  status: 'Pending',
  confirmBy: AT,
  proposal: null,
  ...changes,
});
const proposal = { start: '2027-03-01', end: '2027-03-02', confirmBy: '2027-01-05T13:00:00Z' };

describe('the state of a reservation', () => {
  it('waits while the time runs, and ran out from the very second at which it ends', () => {
    expect(stateOf(reservation(), END - 1)).toEqual({ kind: 'unconfirmed', confirmBy: END, left: 1 });
    expect(stateOf(reservation(), END)).toEqual({ kind: 'unconfirmed', confirmBy: END, left: 0 });
    expect(stateOf(reservation(), END + 5000)).toEqual({ kind: 'unconfirmed', confirmBy: END, left: 0 });
  });

  it('is confirmed or cancelled whatever time is written', () => {
    expect(stateOf(reservation({ status: 'Confirmed' }), END)).toEqual({ kind: 'confirmed' });
    expect(stateOf(reservation({ status: 'Cancelled', proposal }), END)).toEqual({ kind: 'cancelled' });
    expect(confirmByOf(reservation({ status: 'Cancelled', proposal }))).toBeUndefined();
  });

  it('says that new days wait, with their time, also on a confirmed one', () => {
    const changed = reservation({ status: 'Confirmed', confirmBy: null, proposal });

    expect(stateOf(changed, END)).toEqual({ kind: 'newDates', confirmBy: Date.parse(proposal.confirmBy), left: 3_600_000 });
  });

  it('writes the time that is left in minutes and seconds, a started second included', () => {
    expect([leftText(600_000), leftText(61_000), leftText(60_001), leftText(999), leftText(1), leftText(0)]).toEqual([
      '10:00',
      '1:01',
      '1:01',
      '0:01',
      '0:01',
      '0:00',
    ]);
  });
});

describe('the rows of the pages', () => {
  it('shows a row that came twice once, where it came first, with what was said last', () => {
    const one = reservation({ reservationId: 'one' });
    const two = reservation({ reservationId: 'two' });
    const three = reservation({ reservationId: 'three' });
    const rows = rowsOnce([
      { items: [two, one], total: 3 },
      { items: [{ ...one, status: 'Confirmed' }, three], total: 3 },
    ]);

    expect(rows.map((row) => [row.reservationId, row.status])).toEqual([
      ['two', 'Pending'],
      ['one', 'Confirmed'],
      ['three', 'Pending'],
    ]);
  });
});
