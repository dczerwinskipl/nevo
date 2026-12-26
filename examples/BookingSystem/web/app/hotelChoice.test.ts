import { expect, it } from 'vitest';

import { chosenHotel, hotelsToChoose } from './hotelChoice';

const rights = {
  rooms: { rights: [{ permission: 'rooms.read', allHotels: false, hotels: ['c', 'b', 'a', 'd'] }] },
  reservations: { rights: [{ permission: 'reservations.read', allHotels: false, hotels: ['c', 'b', 'a'] }] },
  availability: { rights: [] },
};
// "c" has no name, "d" opens no place.
const hotels = hotelsToChoose(rights, [
  { hotelId: 'a', name: 'Zielona' },
  { hotelId: 'b', name: 'Bałtyk' },
]);

it('has the hotels that open a place, by name, those without one last', () => {
  expect(hotels.map((hotel) => hotel.hotelId)).toEqual(['b', 'a', 'c']);
});

it('keeps the remembered hotel', () => {
  expect(chosenHotel(hotels, 'a')?.hotelId).toBe('a');
});

it.each([null, 'd', 'gone'])('takes the first by name when the remembered one is %s', (remembered) => {
  expect(chosenHotel(hotels, remembered)?.hotelId).toBe('b');
});
