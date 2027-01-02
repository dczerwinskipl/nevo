import { describe, expect, it } from 'vitest';

import type { Room } from '../read-model';
import { roomEditOf } from './roomEditOf';

const activeRoom: Room = {
  roomId: 'r-1',
  hotelId: 'h-1',
  name: 'Oak',
  capacity: 2,
  status: 'Active',
  version: 'v-1',
};

describe('roomEditOf', () => {
  it('shows present values with nothing to send when there is no draft', () => {
    expect(roomEditOf(undefined, activeRoom)).toEqual({
      name: 'Oak',
      capacity: 2,
      unchanged: true,
      changedSinceSeen: false,
      differs: {},
      send: undefined,
    });
  });

  it('prepares a send with the present version and empty differs when draft matches present version', () => {
    expect(roomEditOf({ name: '  Pine  ', version: 'v-1' }, activeRoom)).toEqual({
      name: '  Pine  ',
      capacity: 2,
      unchanged: false,
      changedSinceSeen: false,
      differs: {},
      send: { name: 'Pine', capacity: 2, version: 'v-1' },
    });
  });

  it('reports differs and uses the present version when the entity changed since the draft began', () => {
    const updated: Room = { ...activeRoom, name: 'Birch', capacity: 4, version: 'v-2' };

    expect(roomEditOf({ name: 'Pine', version: 'v-1' }, updated)).toEqual({
      name: 'Pine',
      capacity: 4,
      unchanged: false,
      changedSinceSeen: true,
      differs: { name: 'Birch', capacity: undefined },
      send: { name: 'Pine', capacity: 4, version: 'v-2' },
    });
  });

  it('reports differs when compare is explicitly set (e.g. after S6 added-already)', () => {
    expect(roomEditOf({ name: 'Pine', capacity: 4, version: 'v-1' }, activeRoom, { compare: true })).toEqual({
      name: 'Pine',
      capacity: 4,
      unchanged: false,
      changedSinceSeen: false,
      differs: { name: 'Oak', capacity: 2 },
      send: { name: 'Pine', capacity: 4, version: 'v-1' },
    });
  });

  it('cannot send when present state is not read yet or rights are unknown', () => {
    expect(roomEditOf({ name: 'Pine', version: 'v-1' }, undefined).send).toBeUndefined();
    expect(roomEditOf({ name: 'Pine', version: 'v-1' }, activeRoom, { rightsKnown: false }).send).toBeUndefined();
  });

  it('cannot send when the room is inactive, while keeping differs when comparing', () => {
    const inactive: Room = { ...activeRoom, status: 'Inactive', version: 'v-2' };

    expect(roomEditOf({ name: 'Pine', version: 'v-1' }, inactive)).toEqual({
      name: 'Pine',
      capacity: 2,
      unchanged: false,
      changedSinceSeen: true,
      differs: { name: 'Oak', capacity: undefined },
      send: undefined,
    });
  });
});
