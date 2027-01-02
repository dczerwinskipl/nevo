/** Shared harness for room operation application tests. */
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';

import { createBookingRouter } from '../app/router';
import type { Room } from '../features/rooms/read-model';
import { A, B, open, replyWith, settle, wideWindow, type Reply } from './application';

export const R1 = '30000000-0000-0000-0000-000000000001';
export const R2 = '30000000-0000-0000-0000-000000000002';
export const R3 = '30000000-0000-0000-0000-000000000003';

export interface StayRow {
  reservationId: string;
  hotelId: string;
  roomId: string;
  roomName: string;
  start: string;
  end: string;
  status: 'Confirmed' | 'Pending';
  confirmBy: string | null;
  proposal: null;
}

export interface RoomWrite {
  path: string;
  body: Record<string, unknown>;
}

export const refusal = (status: number, nevoCode?: string): Reply => ({
  status,
  body: { nevoOutcome: 'failed', nevoCode },
});

export const stayRow = (id: string, roomId: string, status: 'Confirmed' | 'Pending'): StayRow => ({
  reservationId: id,
  hotelId: A,
  roomId,
  roomName: 'A 101',
  start: '2026-12-28',
  end: '2026-12-30',
  status,
  confirmBy: status === 'Pending' ? '2026-12-28T12:00:00Z' : null,
  proposal: null,
});

export function createRoomServer() {
  const state = {
    roomsList: [
      { roomId: R1, hotelId: A, name: 'A 101', capacity: 2, status: 'Active', version: 'v-r1-1' },
      { roomId: R2, hotelId: A, name: 'A 1000', capacity: 4, status: 'Active', version: 'v-r2-1' },
      { roomId: R3, hotelId: A, name: 'A 001', capacity: 2, status: 'Inactive', version: 'v-r3-1' },
    ] as Room[],
    staysByRoom: {
      [R1]: [stayRow('s1', R1, 'Confirmed'), stayRow('s2', R1, 'Pending')],
      [R2]: [],
    } as Record<string, StayRow[]>,
    roomPermissions: ['hotels.manage', 'rooms.manage', 'rooms.read'] as string[],
    roomHotels: [A] as string[],
    otherHotels: [A] as string[],
    roomRightsFail: false,
    canReadReservations: true,
    roomsReadFails: false as number | false,
    staysReadFails: false,
    staysGate: undefined as (() => Promise<void>) | undefined,
    roomsGate: undefined as Promise<void> | undefined,
    writes: [] as RoomWrite[],
    answers: [] as (Reply | ((body: Record<string, unknown>) => Reply))[],
    versionSeq: 1,
  };

  let clickY = 0;

  function install() {
    wideWindow();
    replyWith((url, { method, body }) => {
      const path = url.pathname.replace('/api', '');
      if (path.endsWith('/my-rights')) {
        const service = path.split('/')[1] as 'room-management' | 'availability' | 'reservations';
        if (service === 'room-management' && state.roomRightsFail) {
          return refusal(500);
        }
        const permissions = {
          'room-management': state.roomPermissions,
          availability: ['availability.read'],
          reservations: state.canReadReservations ? ['reservations.read', 'reservations.manage'] : [],
        }[service];
        const hotels = service === 'room-management' ? state.roomHotels : state.otherHotels;

        return {
          body: {
            rights: permissions.map((permission) => ({ permission, allHotels: false, hotels })),
          },
        };
      }
      if (path === '/room-management/hotels') {
        return {
          body: {
            items: [
              { hotelId: A, name: 'Hotel A', version: 'v-hotel-a' },
              { hotelId: B, name: 'Hotel B', version: 'v-hotel-b' },
            ],
            total: 2,
          },
        };
      }
      if (method === 'POST') {
        const sent = body as Record<string, unknown>;
        state.writes.push({ path, body: sent });
        const answer = state.answers.shift();
        if (answer) {
          return typeof answer === 'function' ? answer(sent) : answer;
        }
        state.versionSeq += 1;
        const version = `v-${state.versionSeq}`;
        if (path === '/room-management/rooms') {
          state.roomsList = [
            ...state.roomsList,
            {
              roomId: sent.roomId as string,
              hotelId: sent.hotelId as string,
              name: sent.name as string,
              capacity: sent.capacity as number,
              status: 'Active',
              version,
            },
          ];
        } else if (path === '/room-management/rooms/change') {
          state.roomsList = state.roomsList.map((room) =>
            room.roomId === sent.roomId
              ? { ...room, name: sent.name as string, capacity: sent.capacity as number, version }
              : room,
          );
        } else if (path === '/room-management/rooms/deactivate') {
          state.roomsList = state.roomsList.map((room) =>
            room.roomId === sent.roomId ? { ...room, status: 'Inactive', version } : room,
          );
        }
        return { body: { version } };
      }
      if (path === '/room-management/rooms') {
        const respond = () =>
          state.roomsReadFails
            ? refusal(state.roomsReadFails)
            : {
                body: {
                  items: state.roomsList.filter((r) => r.hotelId === url.searchParams.get('hotelId')),
                  total: state.roomsList.filter((r) => r.hotelId === url.searchParams.get('hotelId')).length,
                },
              };
        return state.roomsGate ? state.roomsGate.then(respond as () => { status?: number; body: unknown }) : respond();
      }
      if (path === '/reservations/find') {
        const respond = () => {
          if (state.staysReadFails) {
            return { status: 500, body: { nevoOutcome: 'failed' } };
          }
          const roomId = url.searchParams.get('roomId');
          const skip = Number(url.searchParams.get('skip') ?? 0);
          const take = Number(url.searchParams.get('take') ?? 20);
          const all = roomId ? (state.staysByRoom[roomId] ?? []) : [];
          return { body: { items: all.slice(skip, skip + take), total: all.length } };
        };
        return state.staysGate ? state.staysGate().then(respond) : respond();
      }
      return undefined;
    });
  }

  install();

  const panel = () => document.querySelector<HTMLElement>('[data-panel]')!;
  const press = async (name: string, within_?: HTMLElement) => {
    const scope = within(within_ ?? panel());
    fireEvent.click(scope.getByRole('button', { name }), { detail: 1, clientY: (clickY += 100) });
    await settle();
  };
  const application = (address: string) => open(address, createBookingRouter);
  const reload = async () => {
    const address = location.pathname + location.search;
    cleanup();
    return application(address);
  };
  const later = () => {
    let answer!: (reply: { status?: number; body: unknown }) => void;
    state.answers.push(new Promise((done) => (answer = done)));
    return async (reply: { status?: number; body: unknown }) => {
      answer(reply);
      await settle();
    };
  };
  const holdRooms = () => {
    let release!: () => void;
    state.roomsGate = new Promise((done) => (release = done));
    return async () => {
      await act(async () => release());
      await settle();
    };
  };

  return {
    state,
    panel,
    press,
    application,
    reload,
    later,
    holdRooms,
    shows: (text: string) => screen.queryAllByText(text).length > 0,
    at: () => window.location.pathname,
    operationIds: () => state.writes.map((w) => w.body.operationId as string),
  };
}
