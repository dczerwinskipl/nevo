import { describe, expect, it } from 'vitest';

import type { Reservation } from '../read-model';
import { blockedNights } from './blockedNights';

const NOW = Date.parse('2099-01-01T12:00:00Z');
const running = '2099-01-01T12:15:00Z';
const over = '2099-01-01T11:45:00Z';

const reservation = (changes: Partial<Reservation> = {}): Reservation => ({
  version: '12345678901234567890123456789012',
  reservationId: 'own',
  hotelId: 'hotel',
  roomId: 'room',
  roomName: 'A 104',
  start: '2099-01-04',
  end: '2099-01-07',
  status: 'Confirmed',
  confirmBy: null,
  proposal: null,
  ...changes,
});

describe('blockedNights (example 5)', () => {
  it('blocks nights of the present stay (4th, 5th, 6th) while leaving departure (7th) and prior days (1st-3rd) free', () => {
    const blocked = blockedNights(reservation(), [reservation()], NOW);

    expect([...blocked]).toEqual(['2099-01-04', '2099-01-05', '2099-01-06']);
    expect(blocked.has('2099-01-07')).toBe(false);
    // 1st to 4th has nights 1st, 2nd, 3rd — none of them blocked.
    expect(['2099-01-01', '2099-01-02', '2099-01-03'].some((night) => blocked.has(night))).toBe(false);
  });

  it('includes a running proposal of the reservation itself, and excludes an expired proposal', () => {
    const withRunning = reservation({ proposal: { start: '2099-01-10', end: '2099-01-12', confirmBy: running } });
    const withExpired = reservation({ proposal: { start: '2099-01-10', end: '2099-01-12', confirmBy: over } });

    expect([...blockedNights(withRunning, [], NOW)]).toEqual([
      '2099-01-04',
      '2099-01-05',
      '2099-01-06',
      '2099-01-10',
      '2099-01-11',
    ]);
    expect([...blockedNights(withExpired, [], NOW)]).toEqual(['2099-01-04', '2099-01-05', '2099-01-06']);
  });

  it('still blocks the present stay of an unconfirmed reservation even after its hold ended', () => {
    const expiredOwn = reservation({ status: 'Pending', confirmBy: over });

    expect([...blockedNights(expiredOwn, [expiredOwn], NOW)]).toEqual(['2099-01-04', '2099-01-05', '2099-01-06']);
  });

  it('includes confirmed, running-hold, and running-proposal nights of other reservations of the room', () => {
    const otherConfirmed = reservation({ reservationId: 'other-1', start: '2099-01-12', end: '2099-01-14' });
    const otherPending = reservation({
      reservationId: 'other-2',
      status: 'Pending',
      confirmBy: running,
      start: '2099-01-16',
      end: '2099-01-17',
    });
    const otherExpired = reservation({
      reservationId: 'other-3',
      status: 'Pending',
      confirmBy: over,
      start: '2099-01-18',
      end: '2099-01-20',
    });
    const otherCancelled = reservation({
      reservationId: 'other-4',
      status: 'Cancelled',
      start: '2099-01-21',
      end: '2099-01-23',
    });

    const blocked = blockedNights(
      reservation(),
      [reservation(), otherConfirmed, otherPending, otherExpired, otherCancelled],
      NOW,
    );

    expect([...blocked]).toEqual([
      '2099-01-04',
      '2099-01-05',
      '2099-01-06',
      '2099-01-12',
      '2099-01-13',
      '2099-01-16',
    ]);
  });
});
