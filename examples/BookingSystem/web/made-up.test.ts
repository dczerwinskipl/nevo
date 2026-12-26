// @vitest-environment jsdom
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { readFreeRooms } from './features/rooms/read-model';
import { changeMadeUp, chooseMadeUpState, madeUpReservations } from './made-up';
import { http } from './shared/api/http';

const A = '00000000-0000-0000-0000-00000000000a';
const A101 = '10000000-0000-0000-0000-000000000101';
const A102 = '10000000-0000-0000-0000-000000000102';

/** The module as a page that was just loaded has it: nothing in memory, the same browser. */
const loadedAgain = async () => {
  vi.resetModules();

  return await import('./made-up');
};

const statusOfFirst = async (from = madeUpReservations) => (await from())[0]!.status;

beforeEach(() => localStorage.clear());

it('keeps what was changed after a reload, and shows it to a second window', async () => {
  const otherWindow = await loadedAgain();
  expect(await statusOfFirst(otherWindow.madeUpReservations)).toBe('Pending');

  changeMadeUp(({ reservations }) => (reservations[0]!.status = 'Cancelled'));

  expect(await statusOfFirst(otherWindow.madeUpReservations)).toBe('Cancelled');
  expect(await statusOfFirst((await loadedAgain()).madeUpReservations)).toBe('Cancelled');
});

it('has a way back to the first data', async () => {
  changeMadeUp(({ reservations }) => (reservations[0]!.status = 'Cancelled'));
  chooseMadeUpState('?state=reset');

  expect(await statusOfFirst()).toBe('Pending');
});

describe('the free rooms', () => {
  /** Of the days of one reservation, what is left of the two rooms that the real answer calls free. */
  const freeInDaysOf = async (index: number) => {
    const reservation = (await madeUpReservations())[index]!;
    const rooms = await readFreeRooms(A, reservation.proposal ?? reservation);

    return rooms.map((room) => room.roomId);
  };

  beforeEach(() => {
    vi.spyOn(http, 'get').mockResolvedValue({
      items: [A101, A102].map((roomId) => ({ roomId, hotelId: A })),
    });
  });

  it.each([
    ['a hold whose time runs', 0, [A102]],
    ['a hold whose time ran out', 1, [A101, A102]],
    ['a confirmed stay', 2, [A102]],
    ['a proposal whose time runs', 3, [A101]],
    ['a cancelled stay', 4, [A101, A102]],
  ])('are without the room of %s', async (_, index, free) => {
    expect(await freeInDaysOf(index)).toEqual(free);
  });

  it('have the room again after cancelling', async () => {
    await freeInDaysOf(0);
    changeMadeUp(({ reservations }) => (reservations[0]!.status = 'Cancelled'));

    expect(await freeInDaysOf(0)).toEqual([A101, A102]);
  });
});
