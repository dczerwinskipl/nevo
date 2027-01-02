import { describe, expect, it } from 'vitest';

import type { Reservation } from '../read-model';
import { needsFreeRoom, panelStateOf, type PanelFacts, type RoomFree } from './panelState';
import { takenNights } from '../takenNights';

const NOW = Date.parse('2026-03-10T12:00:00Z');
const running = '2026-03-10T12:10:00Z';
const over = '2026-03-10T11:50:00Z';

const reservation = (changes: Partial<Reservation> = {}): Reservation => ({
  version: '12345678901234567890123456789012',
  reservationId: 'own',
  hotelId: 'hotel',
  roomId: 'room',
  roomName: 'A 101',
  start: '2026-03-20',
  end: '2026-03-23',
  status: 'Pending',
  confirmBy: running,
  proposal: null,
  ...changes,
});
const confirmed = (changes: Partial<Reservation> = {}) =>
  reservation({ status: 'Confirmed', confirmBy: null, ...changes });
const proposed = (confirmBy: string) =>
  confirmed({ proposal: { start: '2026-04-01', end: '2026-04-03', confirmBy } });

const state = (row: Reservation, free: RoomFree = 'yes', facts: Partial<PanelFacts> = {}) =>
  panelStateOf(row, { now: NOW, today: '2026-03-10', firstArrival: '2026-03-11', free, ...facts });

describe('the state of the panel and what it offers', () => {
  it.each([
    ['unconfirmed', reservation(), 'yes', 'unconfirmed', ['confirm', 'changeDates', 'cancel']],
    ['ran out, room free', reservation({ confirmBy: over }), 'yes', 'ranOut', ['reserveAgain', 'cancel']],
    ['ran out, room taken', reservation({ confirmBy: over }), 'no', 'ranOutTaken', ['tryConfirm', 'cancel']],
    ['ran out, unknown', reservation({ confirmBy: over }), 'unknown', 'ranOutUnchecked', ['check', 'cancel']],
    ['ran out, being checked', reservation({ confirmBy: over }), 'checking', 'ranOutChecking', ['cancel']],
    ['ran out, arrival today', reservation({ confirmBy: over, start: '2026-03-10' }), 'yes', 'tooLate', ['cancel']],
    ['confirmed', confirmed(), 'yes', 'confirmed', ['changeDates', 'cancel']],
    ['ended today', confirmed({ start: '2026-03-07', end: '2026-03-10' }), 'yes', 'ended', []],
    ['new dates', proposed(running), 'yes', 'newDates', ['confirmNew', 'keepPresent']],
    ['new dates ran out, free', proposed(over), 'yes', 'newDatesRanOut', ['chooseNewDates', 'keepPresent']],
    ['new dates ran out, taken', proposed(over), 'no', 'newDatesRanOutTaken', ['tryConfirm', 'keepPresent']],
    ['new dates ran out, unknown', proposed(over), 'unknown', 'newDatesRanOutUnchecked', ['check', 'keepPresent']],
    [
      'new dates ran out, checking',
      proposed(over),
      'checking',
      'newDatesRanOutChecking',
      ['chooseNewDates', 'keepPresent'],
    ],
    ['cancelled', reservation({ status: 'Cancelled', confirmBy: null }), 'yes', 'cancelled', ['newInDates']],
    [
      'cancelled, arrival passed',
      reservation({ status: 'Cancelled', confirmBy: null, start: '2026-03-10' }),
      'yes',
      'cancelled',
      [],
    ],
  ] as const)('%s', (_, row, free, kind, actions) => {
    expect(state(row, free)).toEqual({ kind, actions });
  });

  it.each([
    ['first hold, room not free', reservation({ confirmBy: over }), 'no', 'ranOutRefused', ['cancel']],
    ['first hold, room free', reservation({ confirmBy: over }), 'yes', 'ranOut', ['reserveAgain', 'cancel']],
    ['first hold, not known', reservation({ confirmBy: over }), 'unknown', 'ranOutUnchecked', ['check', 'cancel']],
    ['new dates, days not free', proposed(over), 'no', 'newDatesRanOutRefused', ['keepPresent']],
    ['new dates, days free', proposed(over), 'yes', 'newDatesRanOut', ['chooseNewDates', 'keepPresent']],
    ['new dates, not known', proposed(over), 'unknown', 'newDatesRanOutUnchecked', ['check', 'keepPresent']],
  ] as const)('after a refused confirmation: %s', (_, row, free, kind, actions) => {
    expect(state(row, free, { confirmRefused: true })).toEqual({ kind, actions });
  });

  it('asks who has the room only for a hold or proposal that ran out and can still be acted on', () => {
    const facts = { now: NOW, today: '2026-03-10' };

    expect(needsFreeRoom(reservation({ confirmBy: over }), facts)).toBe(true);
    expect(needsFreeRoom(reservation(), facts)).toBe(false);
    expect(needsFreeRoom(reservation({ confirmBy: over, start: '2026-03-10' }), facts)).toBe(false);
    expect(needsFreeRoom(confirmed(), facts)).toBe(false);
    expect(needsFreeRoom(proposed(over), facts)).toBe(true);
    expect(needsFreeRoom(proposed(running), facts)).toBe(false);
  });
});

describe('the taken nights of a room', () => {
  const nights = (...rows: Reservation[]) => [...takenNights(rows, 'own', NOW)];
  const other = (changes: Partial<Reservation>) => reservation({ reservationId: 'other', ...changes });

  it('are those of confirmed stays and of holds whose time runs, without the day of departure', () => {
    expect(nights(other({ status: 'Confirmed', confirmBy: null }))).toEqual(['2026-03-20', '2026-03-21', '2026-03-22']);
    expect(nights(other({ start: '2026-03-30', end: '2026-04-01' }))).toEqual(['2026-03-30', '2026-03-31']);
  });

  it('are those of new dates whose time runs, beside the present ones', () => {
    const row = other({ ...proposed(running), reservationId: 'other', end: '2026-03-21' });

    expect(nights(row)).toEqual(['2026-03-20', '2026-04-01', '2026-04-02']);
  });

  it('leave out what ran out, what is cancelled and the reservation itself', () => {
    expect(nights(other({ confirmBy: over }), other({ status: 'Cancelled' }), reservation())).toEqual([]);
  });
});
