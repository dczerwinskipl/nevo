import { describe, expect, it } from 'vitest';

import { listSearch } from '../features/reservations/list/listAddress';
import { staySearch } from '../features/reservations/reserve/stayDays';
import { roomsSearch } from '../features/rooms/list/roomsSearch';

describe('the parameters of an address', () => {
  it('keeps what is right', () => {
    expect(listSearch({ view: 'past', room: 'r', from: '2027-01-05', to: '2027-01-08' })).toEqual({
      view: 'past',
      room: 'r',
      from: '2027-01-05',
      to: '2027-01-08',
    });
    expect(staySearch({ arrival: '2027-01-05', people: 3, stayRoom: 'r' })).toEqual({
      arrival: '2027-01-05',
      people: 3,
      stayRoom: 'r',
    });
    expect(roomsSearch({ view: 'inactive', q: 'oak' })).toEqual({ view: 'inactive', q: 'oak' });
  });

  it('names what is wrong without a value, so that the address does not bring it back', () => {
    expect(listSearch({ view: 'soon', room: 7, from: '2027-02-30', to: ['x'] })).toStrictEqual({
      view: undefined,
      room: undefined,
      from: undefined,
      to: undefined,
    });
    expect(staySearch({ people: 'many', stayRoom: {}, sameRoom: 1 })).toStrictEqual({
      people: undefined,
      stayRoom: undefined,
      sameRoom: undefined,
    });
    expect(roomsSearch({ view: 'all', q: {} })).toStrictEqual({ view: undefined, q: undefined });
  });

  it('keeps days that are no days as they were said, so that the stay can say it', () => {
    expect(staySearch({ arrival: 20270105, departure: 'soon' })).toEqual({ arrival: '20270105', departure: 'soon' });
  });

  it('reads a search for a number or a word of the router as text', () => {
    expect(roomsSearch({ q: 101 })).toEqual({ q: '101' });
    expect(roomsSearch({ q: false })).toEqual({ q: 'false' });
  });

  it('adds nothing that the address does not name', () => {
    expect([listSearch({}), staySearch({}), roomsSearch({})]).toStrictEqual([{}, {}, {}]);
  });
});
