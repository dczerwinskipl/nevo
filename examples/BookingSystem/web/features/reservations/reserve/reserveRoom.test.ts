// @vitest-environment jsdom
/** Reserve room operation (K7, K13, N9): create/retry counts, hotelId, refusal handoff, reload, resize, unknown rights. */
import { cleanup, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { it, resizableWindow, ROOM_1, settle, toldFailures } from '../../../test-support/application';
import { createReservationServer, refusal } from '../../../test-support/reservations';

vi.mock('../../../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

beforeEach(() => {
  localStorage.clear();
  Element.prototype.scrollIntoView = () => {};
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const SUMMARY = `/reservations/new/summary?arrival=2099-01-10&departure=2099-01-13&people=2&stayRoom=${ROOM_1}`;
const sees = (check: () => void) => vi.waitFor(check, { timeout: 3000 });

it('reserves in one request with hotelId, opens the reservation, and survives reload unread without room name in tab (K13, N9)', async () => {
  const srv = createReservationServer();
  await srv.application(SUMMARY);
  srv.state.readFails = 500;

  await srv.press('Reserve room');

  expect(srv.state.writes).toHaveLength(1);
  expect(srv.allHaveHotelId()).toBe(true);
  const id = srv.state.writes[0]!.body.reservationId as string;
  await sees(() => expect(srv.at()).toBe(`/reservations/${id}`));
  // First arrival shows room name from in-memory handoff.
  expect(srv.panel().textContent).toContain('Room A 101 is held');
  // Tab storage never holds backend room name (N9, K13).
  expect(Object.values({ ...sessionStorage }).join('')).not.toContain('A 101');

  // After reload, still shows held without room name (K13).
  await srv.reload();
  expect(srv.panel().textContent).toContain('The room is held');
  expect(srv.panel().textContent).not.toContain('Room A 101 is held');
});

it('replays after lost answer + reload even when reservation was cancelled meanwhile (K7, N4)', async () => {
  const srv = createReservationServer();
  await srv.application(SUMMARY);
  srv.state.answers.push((path, body) => srv.applyLost(path, body));

  await srv.press('Reserve room');
  await sees(() => expect(srv.panel().textContent).toContain('Could not reserve room A 101'));
  const id = srv.state.writes[0]!.body.reservationId as string;

  // Colleague cancels the newly created reservation before Try again (K7).
  srv.colleagueChange(id, { status: 'Cancelled', confirmBy: null });

  await srv.reload();
  expect(srv.state.writes).toHaveLength(1);
  expect(screen.getByText('We do not know whether “Reserve room” was done')).toBeTruthy();

  await srv.press('Try again');

  expect(srv.state.writes).toHaveLength(2);
  expect(srv.state.writes[1]!.body).toEqual(srv.state.writes[0]!.body);
  await sees(() => expect(srv.at()).toBe(`/reservations/${id}`));
  await sees(() => expect(srv.panel().textContent).toContain('Cancelled'));
  expect(screen.getByText('This was done. It has been changed since.')).toBeTruthy();
});

it('returns to ChooseRoom via step store on room.not-available without history state', async () => {
  const srv = createReservationServer();
  await srv.application(SUMMARY);
  srv.state.answers.push(refusal(409, 'room.not-available'));

  await srv.press('Reserve room');

  await sees(() => expect(srv.at()).toBe('/reservations/new'));
  expect(srv.panel().textContent).toContain('Room A 101 is no longer free');
});

it('survives resize wide to phone without page context, and reports failure above list when left', async () => {
  const srv = createReservationServer();
  const layout = resizableWindow();
  const { router } = await srv.application(SUMMARY);
  const finish = srv.later();

  await srv.press('Reserve room');
  await layout.becomePhone();
  await router.navigate({ to: '/reservations' });
  await settle();

  await finish(refusal(500));

  await sees(() => expect(toldFailures()).toEqual(['Could not reserve room A 101A 101, 10 – 13 Jan 2099']));
});

it('waits with Try again when rights are unknown (F2 / N8), and restores actions on retry without writing', async () => {
  const srv = createReservationServer();
  await srv.application(SUMMARY);
  srv.state.answers.push({ status: 0, body: {} });
  await srv.press('Reserve room');

  // Availability rights fail alone: panel shows retry button and disables Reserve room.
  srv.state.availabilityRightsFail = true;
  await srv.reload();

  expect(screen.queryByText('We do not know whether “Reserve room” was done')).toBeNull();
  expect(srv.panel().textContent).toContain('Could not load the reservations');
  expect(screen.getByRole('button', { name: 'Reserve room' })).toHaveProperty('disabled', true);
  expect(srv.state.writes).toHaveLength(1);

  srv.state.availabilityRightsFail = false;
  await srv.press('Try again');

  await sees(() => expect(screen.getByText('We do not know whether “Reserve room” was done')).toBeTruthy());
  expect(screen.getByRole('button', { name: 'Reserve room' })).toHaveProperty('disabled', false);
  expect(srv.state.writes).toHaveLength(1);
});

it('stays busy during a slow post-replay read and blocks a second write (F1)', async () => {
  const srv = createReservationServer();
  await srv.application(SUMMARY);
  srv.state.answers.push((path, body) => srv.applyLost(path, body));
  await srv.press('Reserve room');
  await sees(() => expect(srv.panel().textContent).toContain('Could not reserve room A 101'));
  const madeId = srv.state.writes[0]!.body.reservationId as string;

  const release = srv.holdRead();
  await new Promise((r) => setTimeout(r, 800));
  await srv.press('Reserve room');

  // Still busy while GET /reservations/{id} is in flight; pressing again does not send a third POST.
  expect(screen.getByRole('button', { name: 'Reserving' }).getAttribute('aria-disabled')).toBe('true');
  await srv.press('Reserving');
  expect(srv.state.writes).toHaveLength(2);

  await release();
  await sees(() => expect(srv.at()).toBe(`/reservations/${madeId}`));
  expect(srv.state.writes).toHaveLength(2);
});
