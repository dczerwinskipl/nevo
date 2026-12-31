import { describe, expect, it } from 'vitest';

import { chosenHotel, hotelsToChoose, managedHotels } from './hotelChoice';

const rights = {
  rooms: { rights: [{ permission: 'rooms.read', allHotels: false, hotels: ['c', 'b', 'a', 'd'] }] },
  reservations: { rights: [{ permission: 'reservations.read', allHotels: false, hotels: ['c', 'b', 'a'] }] },
  availability: { rights: [] },
};
// "c" has no name, "d" opens no place.
const hotels = hotelsToChoose(rights, [
  { hotelId: 'a', name: 'Zielona', version: 'v1' },
  { hotelId: 'b', name: 'Bałtyk', version: 'v2' },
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

describe('the hotels of Hotels', () => {
  const right = (permission: string, ids: string[], allHotels = false) => ({ permission, allHotels, hotels: ids });
  const managed = (
    rights: Parameters<typeof managedHotels>[0],
    listed: { hotelId: string; name: string; version: string }[],
  ) => managedHotels(rights, hotelsToChoose(rights, listed));
  const listed = [
    { hotelId: 'a', name: 'Zielona', version: 'v1' },
    { hotelId: 'b', name: 'Bałtyk', version: 'v2' },
  ];

  it('are those the user may manage, named or not, and say whether their rooms can be read', () => {
    const rights = {
      rooms: { rights: [right('hotels.manage', ['a', 'c']), right('rooms.read', ['a', 'b'])] },
      reservations: { rights: [right('reservations.read', ['a', 'b', 'c'])] },
      availability: { rights: [] },
    };

    expect(managed(rights, listed)).toEqual([
      { hotelId: 'a', name: 'Zielona', version: 'v1', readsRooms: true },
      { hotelId: 'c', name: undefined, version: undefined, readsRooms: false },
    ]);
  });

  it('are every hotel of the list with the right for all hotels', () => {
    const rights = { rooms: { rights: [right('hotels.manage', [], true), right('rooms.read', [], true)] } };

    expect(managed(rights, listed).map((hotel) => hotel.hotelId)).toEqual(['b', 'a']);
  });
});
