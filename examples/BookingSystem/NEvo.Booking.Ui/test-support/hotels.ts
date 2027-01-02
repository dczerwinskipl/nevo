/** Shared harness for hotel operation application tests. */
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';

import { createBookingRouter } from '../app/router';
import { A, B, open, replyWith, settle, wideWindow, type Reply } from './application';

export const C = '00000000-0000-0000-0000-00000000000c';

export interface HotelWrite {
  path: string;
  body: {
    operationId: string;
    hotelId: string;
    name?: string;
    version?: string;
  };
}

export const refusal = (status: number, nevoCode?: string): Reply => ({
  status,
  body: { nevoOutcome: 'failed', nevoCode },
});

const items = (list: unknown[]) => ({ body: { items: list, total: list.length } });

export function createHotelServer() {
  const state = {
    names: new Map<string, { name: string; version: string }>([
      [A, { name: 'Hotel A', version: `v-${A}-1` }],
      [B, { name: 'Hotel B', version: `v-${B}-1` }],
    ]),
    rooms: { [A]: 2 } as Record<string, number>,
    forAll: false,
    readable: [A, B, C] as string[],
    manageable: [A, B, C] as string[],
    rightsFails: false,
    listFails: false,
    writes: [] as HotelWrite[],
    listGate: undefined as Promise<void> | undefined,
    answers: [] as (Reply | ((body: HotelWrite['body']) => Reply))[],
    versionSeq: 1,
  };

  let clickY = 0;

  function install() {
    wideWindow();
    replyWith((url, { method, body }) => {
      const path = url.pathname.replace('/api', '');
      if (path.endsWith('/my-rights')) {
        const service = path.split('/')[1] as 'room-management' | 'availability' | 'reservations';
        if (service === 'room-management' && state.rightsFails) {
          return refusal(500);
        }
        const permissions = {
          'room-management': ['hotels.manage', 'rooms.manage', 'rooms.read'],
          availability: ['availability.read'],
          reservations: ['reservations.read', 'reservations.manage'],
        }[service];

        return {
          body: {
            rights: permissions.map((permission) => ({
              permission,
              allHotels: state.forAll,
              hotels: state.forAll
                ? []
                : permission === 'rooms.read'
                  ? state.readable
                  : state.manageable,
            })),
          },
        };
      }
      if (method === 'POST') {
        const sent = body as HotelWrite['body'];
        state.writes.push({ path, body: sent });
        const answer = state.answers.shift();
        if (answer) {
          return typeof answer === 'function' ? answer(sent) : answer;
        }
        if (path === '/room-management/hotels/delete') {
          state.names.delete(sent.hotelId);
          return { body: {} };
        }
        state.versionSeq += 1;
        const version = `v-${sent.hotelId}-${state.versionSeq}`;
        state.names.set(sent.hotelId, { name: sent.name!, version });
        return { body: { version } };
      }
      if (path === '/room-management/hotels') {
        const respond = () =>
          (state.listFails
            ? refusal(500)
            : items([...state.names].map(([hotelId, { name, version }]) => ({ hotelId, name, version })))) as {
            status?: number;
            body: unknown;
          };
        return state.listGate ? state.listGate.then(respond) : respond();
      }
      if (path === '/room-management/rooms') {
        const hotelId = url.searchParams.get('hotelId')!;
        return items(
          Array.from({ length: state.rooms[hotelId] ?? 0 }, (_, index) => ({
            roomId: `${index}`,
            hotelId,
            name: `${index}`,
          })),
        );
      }
      return undefined;
    });
  }

  install();

  const panel = () => within(document.querySelector<HTMLElement>('[data-workspace-surface="secondary"]:not([inert])')!);
  const field = () => panel().getByLabelText<HTMLInputElement>('Name of the hotel');
  const type = (name: string) => fireEvent.change(field(), { target: { value: name } });
  const press = async (name: string, within_?: HTMLElement) => {
    const scope = within_ ? within(within_) : panel();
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
  const holdList = () => {
    let release!: () => void;
    state.listGate = new Promise((done) => (release = done));
    return async () => {
      await act(async () => release());
      await settle();
    };
  };

  return {
    state,
    panel,
    field,
    type,
    press,
    application,
    reload,
    later,
    holdList,
    shows: (text: string) => screen.queryAllByText(text).length > 0,
    disabled: (name: string) => panel().getByRole<HTMLButtonElement>('button', { name }).disabled,
    at: () => window.location.pathname,
    operationIds: () => state.writes.map((w) => w.body.operationId),
  };
}
