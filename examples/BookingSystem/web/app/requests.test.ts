// @vitest-environment jsdom
/** The application with its real requests; only the network is replaced. */
import { QueryClientProvider } from '@tanstack/react-query';
import { renderHook, waitFor } from '@testing-library/react';
import { createElement, type ReactNode } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';

import { readFreeRooms } from '../features/rooms/read-model';
import { signIn } from '../shared/session';
import { createQueries } from './queries';
import { useApplication } from './useApplication';

vi.mock('../shared/session', () => ({ currentToken: () => 'token', signIn: vi.fn() }));

const A = '00000000-0000-0000-0000-00000000000a';
const C = '00000000-0000-0000-0000-00000000000c';

/** A body that is not a string is sent as JSON. */
type Answer = { status?: number; body: unknown };

/** How the web server of the UI answers for a service that is down. */
const down: Answer = { status: 502, body: '<html><body><h1>502 Bad Gateway</h1></body></html>' };

const of = (...permissions: string[]): Answer => ({
  body: { rights: permissions.map((permission) => ({ permission, allHotels: false, hotels: [A, C] })) },
});

const everywhere = (...permissions: string[]): Answer => ({
  body: { rights: permissions.map((permission) => ({ permission, allHotels: true, hotels: [] })) },
});

const NONE: Answer = { body: { rights: [] } };

let services: Record<string, (query: URLSearchParams) => Answer>;
let asked: string[];

/** The HTTP client asks through XMLHttpRequest; this one answers from `services`, by the path under `/api`. */
class Network {
  status = 0;
  readyState = 0;
  responseText = '';
  onloadend: (() => void) | null = null;
  private url!: URL;
  open(_: string, url: string) {
    this.url = new URL(url, location.href);
  }
  setRequestHeader() {}
  getAllResponseHeaders = () => '';
  addEventListener() {}
  abort() {}
  send() {
    const path = this.url.pathname.replace('/api', '');
    asked.push(path + this.url.search);
    const { status = 200, body } = services[path]!(this.url.searchParams);
    this.status = status;
    this.readyState = 4;
    this.responseText = typeof body === 'string' ? body : JSON.stringify(body);
    queueMicrotask(() => this.onloadend?.());
  }
}

/** Every service answers as for reception of the hotels A and C; a test changes what it is about. */
function serve(change: Record<string, Answer> = {}) {
  const answers: Record<string, Answer> = {
    '/room-management/my-rights': of('rooms.read'),
    '/availability/my-rights': of('availability.read'),
    '/reservations/my-rights': of('reservations.read', 'reservations.manage'),
    '/room-management/hotels': { body: { items: [{ hotelId: A, name: 'Hotel A' }], total: 1 } },
    ...change,
  };
  services = Object.fromEntries(Object.entries(answers).map(([path, answer]) => [path, () => answer]));
}

function application() {
  const client = createQueries();

  return renderHook(useApplication, {
    wrapper: ({ children }: { children: ReactNode }) => createElement(QueryClientProvider, { client }, children),
  }).result;
}

const settled = async () => {
  const result = application();
  await waitFor(() => expect(result.current.state.kind).not.toBe('loading'));

  return result;
};

beforeEach(() => {
  localStorage.clear();
  asked = [];
  vi.stubGlobal('XMLHttpRequest', Network);
  vi.mocked(signIn).mockClear();
});
afterEach(() => vi.unstubAllGlobals());

it('puts the rights of the three services together and names the hotels of the list', async () => {
  serve();

  const result = await settled();

  expect(result.current.state).toMatchObject({
    kind: 'open',
    places: ['reservations'],
    hotel: { hotelId: A, name: 'Hotel A' },
    hotels: [{ hotelId: A, name: 'Hotel A' }, { hotelId: C }],
  });
});

it.each(['rooms', 'availability', 'reservations'] as const)(
  'takes the rights to %s as unknown when its service is down',
  async (module) => {
    serve({ [`/${module === 'rooms' ? 'room-management' : module}/my-rights`]: down });

    const result = await settled();

    expect(result.current.state).toMatchObject({ kind: 'open', places: ['reservations'] });
    expect(result.current.rights[module]).toBeUndefined();
  },
);

it('cannot check the rights when all three are missing, also with a 500', async () => {
  const failed = { status: 500, body: { title: 'Failed' } };
  serve({ '/room-management/my-rights': down, '/availability/my-rights': { ...down, status: 504 }, '/reservations/my-rights': failed });

  expect((await settled()).current.state).toEqual({ kind: 'rights-unchecked' });
});

it('has no access with no rights, and does not ask for the hotels', async () => {
  serve({ '/room-management/my-rights': NONE, '/availability/my-rights': NONE, '/reservations/my-rights': NONE });

  expect((await settled()).current.state).toEqual({ kind: 'no-access' });
  expect(asked).not.toContainEqual(expect.stringContaining('/room-management/hotels'));
});

it('takes the hotels of a right for all of them from every page of the list', async () => {
  const listed = Array.from({ length: 230 }, (_, index) => ({
    hotelId: `00000000-0000-0000-0000-${String(index + 1).padStart(12, '0')}`,
    name: `Hotel ${index + 1}`,
  }));
  serve({
    '/room-management/my-rights': everywhere('rooms.read'),
    '/availability/my-rights': everywhere('availability.read'),
    '/reservations/my-rights': everywhere('reservations.read'),
  });
  services['/room-management/hotels'] = (query) => {
    const skip = Number(query.get('skip'));

    return { body: { items: listed.slice(skip, skip + Number(query.get('take'))), total: listed.length } };
  };

  const result = await settled();

  expect(result.current.state).toMatchObject({ kind: 'open', hotel: { name: 'Hotel 1' } });
  expect(result.current.state.kind === 'open' && result.current.state.hotels).toHaveLength(230);
  expect(asked.filter((path) => path.startsWith('/room-management/hotels'))).toEqual(
    [0, 100, 200].map((skip) => `/room-management/hotels?skip=${skip}&take=100`),
  );
});

it('keeps the rights and the names it has when a later reading fails', async () => {
  serve();
  const result = await settled();

  serve({ '/room-management/my-rights': down, '/room-management/hotels': down });
  asked = [];
  result.current.retry();
  await waitFor(() => expect(asked).toContainEqual(expect.stringContaining('/room-management/hotels')));
  await new Promise((done) => setTimeout(done, 20));

  expect(result.current.rights.rooms).toBeDefined();
  expect(result.current.state).toMatchObject({ hotel: { name: 'Hotel A' } });
});

it('signs in again after a 401', async () => {
  const expired = { status: 401, body: '' };
  serve({ '/room-management/my-rights': expired, '/availability/my-rights': expired, '/reservations/my-rights': expired });

  application();

  await waitFor(() => expect(signIn).toHaveBeenCalled());
});

it('takes the free rooms as Availability tells them', async () => {
  const items = [{ roomId: '10000000-0000-0000-0000-000000000101', hotelId: A }];
  serve({ '/availability/free-rooms': { body: { items } } });

  expect(await readFreeRooms(A, { start: '2027-01-04', end: '2027-01-05' })).toEqual(items);
  expect(asked).toEqual([`/availability/free-rooms?hotelId=${A}&start=2027-01-04&end=2027-01-05`]);
});
