/** Shared harness for reservation operation application tests. */
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';

import { createBookingRouter } from '../app/router';
import type { Reservation } from '../features/reservations/read-model';
import { A, B, open, replyWith, ROOM_1, ROOM_2, ROOM_OF_B, settle, wideWindow, type Reply } from './application';

export const STAY_1 = 'e0000000-0000-0000-0000-000000000101';
export const STAY_2 = 'e0000000-0000-0000-0000-000000000102';

export const soon = () => new Date(Date.now() + 10 * 60_000).toISOString();
export const past = () => new Date(Date.now() - 60_000).toISOString();

export const refusal = (status: number, nevoCode?: string): { status: number; body: unknown } => ({
  status,
  body: nevoCode ? { nevoOutcome: 'failed', nevoCode } : { nevoOutcome: 'failed' },
});

export interface ReservationWrite {
  path: string;
  body: Record<string, unknown>;
}

export const makeRow = (changes: Partial<Reservation> = {}): Reservation => ({
  version: 'v-1',
  reservationId: STAY_1,
  hotelId: A,
  roomId: ROOM_1,
  roomName: 'A 101',
  start: '2099-01-10',
  end: '2099-01-13',
  status: 'Pending',
  confirmBy: soon(),
  proposal: null,
  ...changes,
});

export function createReservationServer(...initial: Reservation[]) {
  const rows = new Map<string, Reservation>((initial.length ? initial : [makeRow()]).map((r) => [r.reservationId, r]));
  let versionSeq = 1;
  const nextVersion = () => `v-${++versionSeq}`;

  const state = {
    rows,
    writes: [] as ReservationWrite[],
    /** Recorded operationId -> equal response (without `replayed`). */
    recorded: new Map<string, { status?: number; body: { version: string } }>(),
    answers: [] as (Reply | ((path: string, body: Record<string, unknown>) => Reply | undefined))[],
    freeRoomIds: [ROOM_1, ROOM_2, ROOM_OF_B] as string[],
    reservationPermissions: ['reservations.read', 'reservations.manage'] as string[],
    roomPermissions: ['rooms.read', 'rooms.manage', 'hotels.manage'] as string[],
    availabilityPermissions: ['availability.read'] as string[],
    reservationRightsFail: false,
    roomRightsFail: false,
    availabilityRightsFail: false,
    readFails: false as number | false,
    readGate: undefined as Promise<void> | undefined,
    hotels: [A, B] as string[],
  };

  let clickY = 0;

  function applyMutation(path: string, body: Record<string, unknown>): { status?: number; body: unknown } {
    const opId = body.operationId as string | undefined;
    if (opId && state.recorded.has(opId)) {
      // Equal first and repeat responses without `replayed` (AC54).
      return state.recorded.get(opId)!;
    }

    const version = nextVersion();
    if (path === '/reservations') {
      const id = body.reservationId as string;
      if (state.rows.has(id)) {
        return refusal(409, 'reservation.already-made') as { status?: number; body: unknown };
      }
      state.rows.set(id, {
        version,
        reservationId: id,
        hotelId: body.hotelId as string,
        roomId: body.roomId as string,
        roomName: body.roomId === ROOM_2 ? 'A 102' : 'A 101',
        start: body.start as string,
        end: body.end as string,
        status: 'Pending',
        confirmBy: soon(),
        proposal: null,
      });
      const response = { body: { version } };
      if (opId) state.recorded.set(opId, response);
      return response;
    }

    const id = body.reservationId as string;
    const current = state.rows.get(id);
    if (!current || current.hotelId !== body.hotelId) {
      return refusal(404, 'not-found') as { status?: number; body: unknown };
    }
    if (body.version !== current.version) {
      return refusal(409, 'concurrency-conflict') as { status?: number; body: unknown };
    }

    if (path === '/reservations/confirm') {
      state.rows.set(
        id,
        current.proposal
          ? {
              ...current,
              version,
              start: current.proposal.start,
              end: current.proposal.end,
              status: 'Confirmed',
              confirmBy: null,
              proposal: null,
            }
          : { ...current, version, status: 'Confirmed', confirmBy: null },
      );
    } else if (path === '/reservations/cancel') {
      state.rows.set(id, { ...current, version, status: 'Cancelled', confirmBy: null, proposal: null });
    } else if (path === '/reservations/withdraw-change') {
      state.rows.set(id, { ...current, version, proposal: null });
    } else if (path === '/reservations/change-period') {
      state.rows.set(id, {
        ...current,
        version,
        proposal: { start: body.start as string, end: body.end as string, confirmBy: soon() },
      });
    } else if (path === '/reservations/reserve-again') {
      const madeId = body.newReservationId as string;
      const newVersion = nextVersion();
      state.rows.set(madeId, {
        ...current,
        version: newVersion,
        reservationId: madeId,
        status: 'Pending',
        confirmBy: soon(),
        proposal: null,
      });
      state.rows.set(id, { ...current, version, status: 'Cancelled', confirmBy: null, proposal: null });
      const response = { body: { version: newVersion } };
      if (opId) state.recorded.set(opId, response);
      return response;
    }

    const response = { body: { version } };
    if (opId) state.recorded.set(opId, response);
    return response;
  }

  function install() {
    wideWindow();
    replyWith((url, { method, body }) => {
      const path = url.pathname.replace('/api', '');
      if (path.endsWith('/my-rights')) {
        const service = path.split('/')[1] as 'room-management' | 'availability' | 'reservations';
        if (service === 'reservations' && state.reservationRightsFail) return refusal(500);
        if (service === 'room-management' && state.roomRightsFail) return refusal(500);
        if (service === 'availability' && state.availabilityRightsFail) return refusal(500);
        const permissions = {
          'room-management': state.roomPermissions,
          availability: state.availabilityPermissions,
          reservations: state.reservationPermissions,
        }[service];
        return {
          body: { rights: permissions.map((permission) => ({ permission, allHotels: false, hotels: state.hotels })) },
        };
      }

      if (method === 'POST') {
        const sent = body as Record<string, unknown>;
        state.writes.push({ path, body: sent });
        const custom = state.answers.shift();
        if (custom) {
          const reply = typeof custom === 'function' ? custom(path, sent) : custom;
          if (reply !== undefined) return reply;
        }
        return applyMutation(path, sent);
      }

      const one = /^\/reservations\/([0-9a-f-]{36})$/.exec(path)?.[1];
      if (one) {
        const respond = () => {
          if (state.readFails) return refusal(state.readFails);
          const found = state.rows.get(one);
          return found ? { body: { ...found } } : refusal(404, 'not-found');
        };
        return state.readGate ? state.readGate.then(respond) : respond();
      }

      if (path === '/reservations/find') {
        const hotelId = url.searchParams.get('hotelId');
        const view = url.searchParams.get('view');
        const roomId = url.searchParams.get('roomId');
        const items = [...state.rows.values()].filter(
          (each) =>
            each.hotelId === hotelId &&
            each.status !== 'Cancelled' &&
            (view !== 'Waiting' || each.status === 'Pending' || each.proposal !== null) &&
            (!roomId || each.roomId === roomId),
        );
        return { body: { items, total: items.length } };
      }

      if (path === '/availability/free-rooms') {
        const hotelId = url.searchParams.get('hotelId');
        const items = state.freeRoomIds.map((roomId) => ({ roomId, hotelId }));
        return { body: { items, total: items.length } };
      }

      return undefined;
    });
  }

  install();

  const panel = () => document.querySelector<HTMLElement>('[data-panel]')!;
  const press = async (name: string | RegExp, within_?: HTMLElement) => {
    const scope = within(within_ ?? panel());
    const button = await scope.findByRole('button', { name }, { timeout: 3000 });
    // As a browser does it: the pressed button has the focus.
    act(() => button.focus());
    fireEvent.click(button, { detail: 1, clientY: (clickY += 100) });
    await settle();
  };
  const application = (address: string) => open(address, createBookingRouter);
  const reload = async () => {
    const address = location.pathname + location.search;
    cleanup();
    return application(address);
  };
  const later = () => {
    let resolve!: (reply: { status?: number; body: unknown }) => void;
    state.answers.push(new Promise((done) => (resolve = done)));
    return async (reply: { status?: number; body: unknown }) => {
      resolve(reply);
      await settle();
    };
  };
  const colleagueChange = (id: string, changes: Partial<Reservation>) => {
    const current = state.rows.get(id)!;
    const version = nextVersion();
    state.rows.set(id, { ...current, ...changes, version });
    return version;
  };
  const holdRead = () => {
    let release!: () => void;
    state.readGate = new Promise((done) => (release = done));
    return async () => {
      state.readGate = undefined;
      await act(async () => release());
      await settle();
    };
  };
  const applyLost = (path: string, body: Record<string, unknown>) => {
    applyMutation(path, body);
    return { status: 0, body: {} };
  };

  return {
    state,
    panel,
    press,
    application,
    reload,
    later,
    holdRead,
    colleagueChange,
    applyLost,
    shows: (text: string) => screen.queryAllByText(text).length > 0,
    at: () => window.location.pathname,
    operationIds: () => state.writes.map((w) => w.body.operationId as string),
    allHaveHotelId: () => state.writes.every((w) => typeof w.body.hotelId === 'string' && w.body.hotelId.length > 0),
  };
}
