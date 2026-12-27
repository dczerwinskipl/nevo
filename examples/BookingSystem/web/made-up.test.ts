// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import {
  chooseMadeUpState,
  madeUpFreeRooms,
  madeUpHotelChange,
  madeUpHotels,
  madeUpRights,
  madeUpRoomChange,
  madeUpRooms,
  madeUpStates,
} from './made-up';

const HOTELS = [{ hotelId: '00000000-0000-0000-0000-00000000000a', name: 'Hotel A' }];
const RIGHTS = { rights: [{ permission: 'rooms.read', allHotels: false, hotels: [HOTELS[0]!.hotelId] }] };

const ROOMS = [{ roomId: 'room', hotelId: HOTELS[0]!.hotelId, name: 'A 1', capacity: 2, status: 'Active' as const }];
const FREE = [{ roomId: 'room', hotelId: HOTELS[0]!.hotelId }];

const rooms = () => madeUpRooms(HOTELS[0]!.hotelId, () => Promise.resolve(ROOMS));
const freeRooms = () => madeUpFreeRooms(HOTELS[0]!.hotelId, () => Promise.resolve(FREE));
const rights = () => madeUpRights('rooms', () => Promise.resolve(RIGHTS));
const hotels = () => madeUpHotels(() => Promise.resolve(HOTELS));

beforeEach(() => localStorage.clear());
afterEach(() => vi.unstubAllEnvs());

it('gives the real answers while nobody chose a state', async () => {
  expect(await rights()).toEqual(RIGHTS);
  expect(await hotels()).toEqual(HOTELS);
  expect(await rooms()).toEqual(ROOMS);
  expect(await freeRooms()).toEqual(FREE);
});

it('offers made-up rooms that are all free in a state of them', async () => {
  chooseMadeUpState('?state=many-rooms');

  expect(await rooms()).toHaveLength(120);
  expect((await freeRooms()).map((room) => room.roomId)).toEqual((await rooms()).map((room) => room.roomId));
});

it('answers for a chosen state until normal is chosen', async () => {
  expect(chooseMadeUpState('?state=rights-unknown')).toBe(true);
  await expect(rights()).rejects.toThrow();

  expect(chooseMadeUpState('?state=normal')).toBe(true);
  expect(await rights()).toEqual(RIGHTS);
});

it('keeps the real hotels in a state that is only about their names', async () => {
  chooseMadeUpState('?state=long-names');

  expect((await hotels())[0]!.name).toContain('Hotel A');
  expect((await hotels())[0]!.name.length).toBeGreaterThan(60);
});

it.each(['no-hotels', 'no-hotels-reception'])('has a right for all hotels and none of them in %s', async (state) => {
  chooseMadeUpState(`?state=${state}`);

  expect((await rights()).rights).toContainEqual({ permission: 'rooms.read', allHotels: true, hotels: [] });
  expect(await hotels()).toEqual([]);
});

describe('the built application', () => {
  it.each(madeUpStates)('does not know ?state=%s', (state) => {
    vi.stubEnv('DEV', false);

    expect(chooseMadeUpState(`?state=${state}`)).toBe(false);
    expect(localStorage.length).toBe(0);
  });

  it('gives the real answers, also with a state the browser kept', async () => {
    chooseMadeUpState('?state=rights-unknown');
    vi.stubEnv('DEV', false);

    expect(await rights()).toEqual(RIGHTS);
    expect(await hotels()).toEqual(HOTELS);
  });
});

describe('an action on a hotel', () => {
  const rename = { kind: 'rename' as const, hotelId: HOTELS[0]!.hotelId, name: 'Hotel Z' };

  it.each([undefined, 'long-names', 'hotel-rooms-unknown'])('is sent in the state %s', async (state) => {
    if (state) {
      chooseMadeUpState(`?state=${state}`);
    }
    const real = vi.fn(() => Promise.resolve());

    await madeUpHotelChange(rename, real);

    expect(real).toHaveBeenCalledOnce();
  });

  it('is not sent in a state that refuses it, and is refused as the HTTP client says it', async () => {
    chooseMadeUpState('?state=hotel-forbidden');
    const real = vi.fn(() => Promise.resolve());

    await expect(madeUpHotelChange(rename, real)).rejects.toMatchObject({ status: 403 });
    expect(real).not.toHaveBeenCalled();
  });

  it('is always sent by the built application', async () => {
    chooseMadeUpState('?state=hotel-forbidden');
    vi.stubEnv('DEV', false);
    const real = vi.fn(() => Promise.resolve());

    await madeUpHotelChange(rename, real);

    expect(real).toHaveBeenCalledOnce();
  });
});

describe('an action on a room', () => {
  it.each([undefined, 'hotel-rooms-unknown'])('is sent in the state %s', async (state) => {
    if (state) {
      chooseMadeUpState(`?state=${state}`);
    }
    const real = vi.fn(() => Promise.resolve());

    await madeUpRoomChange(real);

    expect(real).toHaveBeenCalledOnce();
  });

  it.each(['usual-rooms', 'reservations', 'all-hotels', 'many-hotels', 'room-list', 'many-rooms', 'no-rooms-in-use'])(
    'is not sent in %s',
    async (state) => {
      chooseMadeUpState(`?state=${state}`);
      const real = vi.fn(() => Promise.resolve());

      await madeUpRoomChange(real);

      expect(real).not.toHaveBeenCalled();
    },
  );

  it('rejects without sending in room-refused and sends in the built application', async () => {
    chooseMadeUpState('?state=room-refused');
    const real = vi.fn(() => Promise.resolve());

    await expect(madeUpRoomChange(real)).rejects.toMatchObject({ status: 409, data: { nevoCode: 'room.name-too-long' } });
    expect(real).not.toHaveBeenCalled();

    vi.stubEnv('DEV', false);
    await madeUpRoomChange(real);
    expect(real).toHaveBeenCalledOnce();
  });
});
