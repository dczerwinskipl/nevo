// @vitest-environment jsdom
/** Cancel reservation operation: done, conflict, refusals, unknown, replay with/without intervening change, leave, resize, reload, rights. */
import { cleanup, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { it, resizableWindow, settle, toldFailures } from '../../../test-support/application';
import { createReservationServer, makeRow, refusal, STAY_1 } from '../../../test-support/reservations';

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

const sees = (check: () => void) => vi.waitFor(check, { timeout: 3000 });

it('cancels in one request with hotelId and version after confirmation question', async () => {
  const srv = createReservationServer(makeRow({ status: 'Confirmed', confirmBy: null }));
  await srv.application(`/reservations/${STAY_1}`);

  await srv.press('Cancel reservation');
  await srv.press('Cancel reservation');

  await sees(() => expect(srv.panel().textContent).toContain('Cancelled'));
  expect(srv.state.writes).toHaveLength(1);
  expect(srv.allHaveHotelId()).toBe(true);
  expect(srv.state.writes[0]!.path).toBe('/reservations/cancel');
  expect(document.body.textContent).toContain('Reservation cancelled');
  expect(document.activeElement?.hasAttribute('data-panel-state')).toBe(true);
});

it('handles definitive refusal (reservation.cancelled) and replays with equal identity after reload (F6)', async () => {
  const srv = createReservationServer(makeRow({ status: 'Confirmed', confirmBy: null }));
  await srv.application(`/reservations/${STAY_1}`);

  // Definitive refusal: reservation.cancelled shows present state and forgets the operation.
  srv.state.answers.push(refusal(409, 'reservation.cancelled'));
  await srv.press('Cancel reservation');
  await srv.press('Cancel reservation');
  await sees(() => expect(srv.panel().textContent).toContain('Somebody has just changed this reservation'));
  const firstOp = srv.operationIds()[0];

  // Next cancel attempt after definitive refusal gets a new identity; lose its answer and replay after reload.
  srv.state.answers.push((path, body) => srv.applyLost(path, body));
  await new Promise((r) => setTimeout(r, 800));
  await srv.press('Cancel reservation');
  await srv.press('Cancel reservation');
  await sees(() => expect(srv.panel().textContent).toContain('Could not cancel the reservation'));
  expect(srv.operationIds()[1]).not.toBe(firstOp);

  await srv.reload();
  expect(srv.state.writes).toHaveLength(2);
  expect(screen.getByText('We do not know whether “Cancel reservation” was done')).toBeTruthy();

  await srv.press('Try again');

  expect(srv.operationIds()[2]).toBe(srv.operationIds()[1]);
  await sees(() => expect(document.body.textContent).toContain('Reservation cancelled'));
  expect(screen.queryByText('We do not know whether “Cancel reservation” was done')).toBeNull();
});

it('shows conflict when colleague changed reservation before cancel', async () => {
  const srv = createReservationServer(makeRow({ status: 'Confirmed', confirmBy: null }));
  await srv.application(`/reservations/${STAY_1}`);
  srv.colleagueChange(STAY_1, { start: '2099-01-12', end: '2099-01-15' });

  await srv.press('Cancel reservation');
  await srv.press('Cancel reservation');

  await sees(() => expect(srv.panel().textContent).toContain('Somebody has just changed this reservation'));
  expect(srv.state.writes).toHaveLength(1);
});

it('hides Try again and Cancel while rights are unknown (Note 2 / N8), and reports failure above list when left', async () => {
  const srv = createReservationServer(makeRow({ status: 'Confirmed', confirmBy: null }));
  const layout = resizableWindow();
  await srv.application(`/reservations/${STAY_1}`);
  srv.state.answers.push(refusal(500));

  await srv.press('Cancel reservation');
  await srv.press('Cancel reservation');
  await layout.becomePhone();

  srv.state.reservationRightsFail = true;
  await srv.reload();
  expect(screen.queryByText('We do not know whether “Cancel reservation” was done')).toBeNull();
  expect(screen.queryByRole('button', { name: 'Cancel reservation' })).toBeNull();
  expect(srv.state.writes).toHaveLength(1);

  // Restore rights, leave while running a new cancel -> failure above list.
  srv.state.reservationRightsFail = false;
  const { router: afterReload } = await srv.reload();
  await srv.press('Close', screen.getByRole('alert'));
  const finish = srv.later();
  await srv.press('Cancel reservation');
  await srv.press('Cancel reservation');
  await afterReload.navigate({ to: '/reservations' });
  await settle();
  await finish(refusal(500));

  await sees(() => expect(toldFailures()).toEqual(['Could not cancel the reservationA 101, 10 – 13 Jan 2099']));
}, 15_000);
