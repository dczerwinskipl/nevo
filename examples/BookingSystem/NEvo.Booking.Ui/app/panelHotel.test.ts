// @vitest-environment jsdom
/** A panel whose content belongs to another hotel than the chosen one, with a panel made for the test. */
import { createRootRoute, createRoute, createRouter, useRouterState } from '@tanstack/react-router';
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
import { createElement as h, useEffect, useState } from 'react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { definePanel } from '../shared/panel/definePanel';
import { ListWithPanel } from '../shared/panel/ListWithPanel';
import type { PanelParams } from '../shared/panel/panel';
import { PanelBody } from '../shared/panel/PanelBody';
import { useContentHotel } from '../shared/panel/useContentHotel';
import { AppLayout } from './AppLayout';
import { A, B, it, open, settle, wideWindow } from '../test-support/application';

vi.mock('../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'anna',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

const ELSEWHERE = 'hotel-nobody-can-choose';

/** The hotel of each thing, told when the test says so. */
let answers: Map<string, (hotelId: string) => void>;

function Content({ params }: { params: PanelParams }) {
  const [hotelId, setHotelId] = useState<string>();
  useEffect(() => {
    answers.set(params.id!, setHotelId);
  }, [params.id]);
  const hotel = useContentHotel(hotelId);

  return h(PanelBody, null, hotel === 'shown' ? `content of ${params.id}` : hotel);
}

const panel = definePanel({ id: 'test', first: 'one', steps: { one: { useTitle: () => 'Thing', content: Content } } });

function List() {
  const pathname = useRouterState({ select: (router) => router.location.pathname });
  const id = pathname.split('/')[2];

  return h(ListWithPanel, {
    title: 'List',
    panel: id
      ? {
          definition: panel,
          params: { key: id, id, list: '/reservations', addresses: { one: `/reservations/${id}` } },
          step: 'one',
        }
      : null,
  });
}

function testRouter() {
  const root = createRootRoute({ component: AppLayout });
  const list = createRoute({ getParentRoute: () => root, path: '/reservations', component: List });
  // The address is led by the route that answers it, so the route is named as the application's is.
  const thing = createRoute({ getParentRoute: () => list, path: '$reservationId' });
  const start = createRoute({ getParentRoute: () => root, path: '/', component: () => null });

  return createRouter({ routeTree: root.addChildren([start, list.addChildren([thing])]) });
}

beforeEach(() => {
  answers = new Map();
  localStorage.clear();
  wideWindow();
  Element.prototype.scrollIntoView = () => {};
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const answer = async (id: string, hotelId: string) => {
  await act(async () => answers.get(id)!(hotelId));
  await settle();
};
const chosen = () =>
  screen.getByRole('combobox', { name: /Change hotel/ }).getAttribute('aria-label')!.replace('Change hotel: ', '');
const choose = async (name: string) => {
  fireEvent.keyDown(screen.getByRole('combobox', { name: /Change hotel/ }), { key: 'Enter' });
  await settle();
  fireEvent.keyDown(screen.getByRole('option', { name }), { key: 'Enter' });
  await settle();
};
const application = (address: string) => open(address, testRouter);
const at = () => window.location.pathname;
// The heading of the panel: the calendar of a stay has a hidden one of its own.
const heading = () =>
  document.querySelector('[data-workspace-surface="secondary"]:not([inert]) h2[data-workspace-header-title]')?.textContent ?? null;

it('changes to the hotel of the content, shows nothing of it before, and keeps the panel', async () => {
  await application('/reservations/of-b');
  expect(chosen()).toBe('Hotel A');
  expect(screen.queryByText('content of of-b')).toBeNull();

  await answer('of-b', B);

  expect(chosen()).toBe('Hotel B');
  expect(screen.getByText('content of of-b')).toBeTruthy();
  expect(at()).toBe('/reservations/of-b');
  // The focus stays with the panel; a change of hotel in the navigation would take it to the heading of the page.
  expect(document.activeElement?.textContent).toBe('Thing');
});

it('closes the panel on a change of the hotel, and changes back for it after "Back"', async () => {
  await application('/reservations/of-a');
  await answer('of-a', A);

  await choose('Hotel B');

  expect([at(), heading(), chosen()]).toEqual(['/reservations', null, 'Hotel B']);

  window.history.back();
  await settle();
  await settle();
  await answer('of-a', A);

  expect([at(), chosen()]).toEqual(['/reservations/of-a', 'Hotel A']);
  expect(screen.getByText('content of of-a')).toBeTruthy();
});

it('does not change the hotel for an answer that comes after its panel is closed', async () => {
  const { router } = await application('/reservations/of-b');
  const late = answers.get('of-b')!;
  await act(() => router.navigate({ to: '/reservations' }));

  await act(async () => late(B));
  await settle();

  expect(chosen()).toBe('Hotel A');
});

it('does not change the hotel for an answer of a panel that another one has replaced', async () => {
  const { router } = await application('/reservations/of-b');
  const late = answers.get('of-b')!;
  await act(() => router.navigate({ to: '/reservations/$id', params: { id: 'of-a' } } as never));

  await act(async () => late(B));
  await settle();

  expect(chosen()).toBe('Hotel A');
});

it('keeps the hotel and says that the content is not here, for a hotel that cannot be chosen', async () => {
  await application('/reservations/of-nobody');

  await answer('of-nobody', ELSEWHERE);

  expect(chosen()).toBe('Hotel A');
  expect(screen.getByText('not-here')).toBeTruthy();
});
