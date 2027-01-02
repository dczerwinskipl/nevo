import { parseDate } from '@internationalized/date';
import { describe, expect, it } from 'vitest';

import { listAddressOf, searchOf } from './listAddress';
import { rowWords } from './rowState';

const days = { first: parseDate('2027-01-05'), last: parseDate('2027-01-08') };

describe('the tab and the filters in the address', () => {
  it('is "Current" without a filter when the address says nothing', () => {
    expect(listAddressOf({})).toEqual({ view: 'Current', roomId: undefined, days: undefined });
  });

  it('reads the tab, the room and the days', () => {
    expect(listAddressOf({ view: 'past', room: 'r', from: '2027-01-05', to: '2027-01-08' })).toEqual({
      view: 'Past',
      roomId: 'r',
      days,
    });
  });

  it.each([
    ['an unknown tab', { view: 'soon' }],
    ['one day only', { from: '2027-01-05' }],
    ['a day that is none', { from: '2027-02-30', to: '2027-03-02' }],
    ['days the wrong way round', { from: '2027-01-08', to: '2027-01-05' }],
    ['a period without a night', { from: '2027-01-05', to: '2027-01-05' }],
    ['a number for a room', { room: 7 }],
  ])('leaves out %s', (_, search) => {
    expect(listAddressOf(search)).toEqual({ view: 'Current', roomId: undefined, days: undefined });
  });

  it('writes what changes and nothing else', () => {
    expect(searchOf({ view: 'Waiting' })).toEqual({ view: 'waiting' });
    expect(searchOf({ view: 'Current' })).toEqual({ view: undefined });
    expect(searchOf({ roomId: 'r' })).toEqual({ room: 'r' });
    expect(searchOf({ days })).toEqual({ from: '2027-01-05', to: '2027-01-08' });
    expect(searchOf({ roomId: undefined, days: undefined })).toEqual({ room: undefined, from: undefined, to: undefined });
  });
});

describe('the words of a state', () => {
  const at = { confirmBy: 0, left: 61_000 };
  const ranOut = { confirmBy: 0, left: 0 };

  it.each([
    [{ kind: 'cancelled' }, { key: 'reservations.state.cancelled' }],
    [{ kind: 'confirmed' }, { key: 'reservations.state.confirmed' }],
    [{ kind: 'unconfirmed', ...at }, { key: 'reservations.state.unconfirmedLeft', time: '1:01' }],
    [{ kind: 'unconfirmed', ...ranOut }, { key: 'reservations.state.unconfirmedRanOut' }],
    [{ kind: 'newDates', ...at }, { key: 'reservations.state.newDatesLeft', time: '1:01' }],
    [{ kind: 'newDates', ...ranOut }, { key: 'reservations.state.newDatesRanOut' }],
  ] as const)('%o', (state, words) => {
    expect(rowWords(state)).toEqual(words);
  });
});
