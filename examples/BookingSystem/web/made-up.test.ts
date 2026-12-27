// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { chooseMadeUpState, madeUpHotels, madeUpRights, madeUpStates } from './made-up';

const HOTELS = [{ hotelId: '00000000-0000-0000-0000-00000000000a', name: 'Hotel A' }];
const RIGHTS = { rights: [{ permission: 'rooms.read', allHotels: false, hotels: [HOTELS[0]!.hotelId] }] };

const rights = () => madeUpRights('rooms', () => Promise.resolve(RIGHTS));
const hotels = () => madeUpHotels(() => Promise.resolve(HOTELS));

beforeEach(() => localStorage.clear());
afterEach(() => vi.unstubAllEnvs());

it('gives the real answers while nobody chose a state', async () => {
  expect(await rights()).toEqual(RIGHTS);
  expect(await hotels()).toEqual(HOTELS);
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
