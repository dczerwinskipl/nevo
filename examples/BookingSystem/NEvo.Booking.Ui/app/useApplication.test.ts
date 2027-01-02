// @vitest-environment jsdom
import { QueryClientProvider } from '@tanstack/react-query';
import { act, renderHook, waitFor } from '@testing-library/react';
import { createElement, type ReactNode } from 'react';
import { beforeEach, expect, it, vi } from 'vitest';

import type { Module, ModuleRights } from '../shared/rights';
import { readHotels } from '../features/hotels/read-model/api';
import { readRights } from './api';
import { createQueries } from './queries';
import { useApplication } from './useApplication';

vi.mock('./api', () => ({ readRights: vi.fn() }));
vi.mock('../features/hotels/read-model/api', () => ({ readHotels: vi.fn() }));

const HOTEL = '00000000-0000-0000-0000-00000000000a';
const OTHER = '00000000-0000-0000-0000-00000000000b';

const answer = (...permissions: string[]): ModuleRights => ({
  rights: permissions.map((permission) => ({ permission, allHotels: false, hotels: [HOTEL] })),
});

const ALL: Record<Module, ModuleRights> = {
  rooms: answer('rooms.read'),
  availability: answer('availability.read'),
  reservations: answer('reservations.read'),
};

/** What the application showed, from the first render on. */
function application() {
  const client = createQueries();
  const kinds: string[] = [];
  const view = renderHook(
    () => {
      const present = useApplication();
      kinds.push(present.state.kind);

      return present;
    },
    { wrapper: ({ children }: { children: ReactNode }) => createElement(QueryClientProvider, { client }, children) },
  );
  /** The kinds shown since now, without repeats. */
  const since = () => {
    const from = kinds.length;

    return () => [...new Set(kinds.slice(from))];
  };

  return { ...view, since };
}

beforeEach(() => {
  localStorage.clear();
  vi.mocked(readHotels).mockResolvedValue([]);
});

it('keeps the page while unknown rights are read again, and takes the places when they come', async () => {
  vi.mocked(readRights).mockImplementation((module) =>
    module === 'reservations' ? Promise.resolve(ALL.reservations) : Promise.reject(new Error('down')),
  );
  const { result, since } = application();
  await waitFor(() => expect(result.current.state.kind).toBe('open'));
  const shown = since();

  vi.mocked(readRights).mockImplementation((module) => Promise.resolve(ALL[module]));
  result.current.retry();
  await waitFor(() => expect(result.current.rights.rooms).toBeDefined());

  expect(shown()).toEqual(['open']);
});

it('keeps "rights could not be checked" while they are read again', async () => {
  vi.mocked(readRights).mockImplementation(() => Promise.reject(new Error('down')));
  const { result, since } = application();
  await waitFor(() => expect(result.current.state.kind).toBe('rights-unchecked'));
  const shown = since();

  // Never answers, so what is shown during the reading stays long enough to be seen.
  vi.mocked(readRights).mockImplementation(() => new Promise(() => undefined));
  result.current.retry();
  await new Promise((done) => setTimeout(done, 20));

  expect(shown().filter((kind) => kind !== 'rights-unchecked')).toEqual([]);
});

it('keeps the rights it knows when a later reading fails', async () => {
  vi.mocked(readRights).mockImplementation((module) => Promise.resolve(ALL[module]));
  const { result } = application();
  await waitFor(() => expect(result.current.state.kind).toBe('open'));

  vi.mocked(readRights).mockImplementation(() => Promise.reject(new Error('down')));
  result.current.retry();
  await new Promise((done) => setTimeout(done));

  expect(result.current.state.kind).toBe('open');
  expect(result.current.rights.rooms).toEqual(ALL.rooms);
});

it('does not move the user to another hotel when the names come later', async () => {
  const both = (permission: string): ModuleRights => ({
    rights: [{ permission, allHotels: false, hotels: [HOTEL, OTHER] }],
  });
  vi.mocked(readRights).mockImplementation((module) =>
    module === 'reservations' ? Promise.resolve(both('reservations.read')) : Promise.reject(new Error('down')),
  );
  const { result } = application();
  await waitFor(() => expect(result.current.state).toMatchObject({ kind: 'open', hotel: { hotelId: HOTEL } }));

  // By name the other hotel comes first.
  vi.mocked(readHotels).mockResolvedValue([
    { hotelId: HOTEL, name: 'Z', version: 'v1' },
    { hotelId: OTHER, name: 'A', version: 'v2' },
  ]);
  vi.mocked(readRights).mockImplementation((module) =>
    Promise.resolve(both(module === 'rooms' ? 'rooms.read' : `${module}.read`)),
  );
  result.current.retry();

  await waitFor(() => expect(result.current.state).toMatchObject({ hotel: { hotelId: HOTEL, name: 'Z' } }));
});

it.each(['gone', HOTEL.replace(/.$/, 'f')])(
  'does not move the user when the order of names changes and the remembered hotel (%s) cannot be chosen',
  async (remembered) => {
    localStorage.setItem('nevo-booking.hotel', remembered);
    const both = (module: Module): ModuleRights => ({
      rights: [{ permission: `${module}.read`, allHotels: false, hotels: [HOTEL, OTHER] }],
    });
    vi.mocked(readRights).mockImplementation((module) => Promise.resolve(both(module)));
    vi.mocked(readHotels).mockResolvedValue([
      { hotelId: HOTEL, name: 'K', version: 'v1' },
      { hotelId: OTHER, name: 'Z', version: 'v2' },
    ]);
    const { result } = application();
    await waitFor(() => expect(result.current.state).toMatchObject({ hotel: { hotelId: HOTEL, name: 'K' } }));

    vi.mocked(readHotels).mockResolvedValue([
      { hotelId: HOTEL, name: 'K', version: 'v1' },
      { hotelId: OTHER, name: 'C', version: 'v3' },
    ]);
    result.current.retry();

    await waitFor(() => expect(result.current.state).toMatchObject({ hotels: [{ name: 'C' }, { name: 'K' }] }));
    expect(result.current.state).toMatchObject({ hotel: { hotelId: HOTEL } });
  },
);

it('takes the choice of the user, and remembers it', async () => {
  const both = (module: Module): ModuleRights => ({
    rights: [{ permission: `${module}.read`, allHotels: false, hotels: [HOTEL, OTHER] }],
  });
  vi.mocked(readRights).mockImplementation((module) => Promise.resolve(both(module)));
  const { result } = application();
  await waitFor(() => expect(result.current.state).toMatchObject({ hotel: { hotelId: HOTEL } }));

  act(() => result.current.choose(OTHER));

  expect(result.current.state).toMatchObject({ hotel: { hotelId: OTHER } });
  expect(localStorage.getItem('nevo-booking.hotel')).toBe(OTHER);
});
