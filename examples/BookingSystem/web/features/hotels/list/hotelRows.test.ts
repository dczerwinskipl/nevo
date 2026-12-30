import { expect, it } from 'vitest';

import { hotelRows } from './hotelRows';

const hotel = (hotelId: string, name?: string) => ({ hotelId, name, readsRooms: true });
const ids = (hotels: ReturnType<typeof hotel>[]) => hotelRows(hotels).map((one) => one.hotelId);

it('has the hotels without a name first, by id, then the named ones by name', () => {
  expect(ids([hotel('a', 'Zielona'), hotel('d'), hotel('b', 'Bałtyk'), hotel('c')])).toEqual(['c', 'd', 'b', 'a']);
});

it('counts in names as people do', () => {
  expect(ids([hotel('a', 'Hotel 10'), hotel('b', 'Hotel 9')])).toEqual(['b', 'a']);
});
