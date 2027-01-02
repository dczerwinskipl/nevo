// @vitest-environment jsdom
/** Confirm reservation operation: done, conflict, refusals, unknown, replay, changed-since, leave, resize, reload, rights. */
import { cleanup, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { signIn } from '../../../shared/session';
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

it('confirms in one request with hotelId and version, notifies, and moves focus to state', async () => {
  const srv = createReservationServer(makeRow());
  await srv.application(`/reservations/${STAY_1}`);
  await new Promise((r) => setTimeout(r, 800));

  await srv.press('Confirm reservation');

  await sees(() => expect(srv.panel().textContent).toContain('Confirmed'));
  expect(srv.state.writes).toHaveLength(1);
  expect(srv.allHaveHotelId()).toBe(true);
  expect(srv.state.writes[0]!.path).toBe('/reservations/confirm');
  expect(srv.state.writes[0]!.body).toMatchObject({ reservationId: STAY_1, version: 'v-1' });
  expect(document.body.textContent).toContain('The room is reserved');
  await sees(() => expect(document.activeElement?.hasAttribute('data-panel-state')).toBe(true));
});

it('handles concurrency-conflict by showing present state without a second write', async () => {
  const srv = createReservationServer(makeRow());
  await srv.application(`/reservations/${STAY_1}`);
  srv.colleagueChange(STAY_1, { status: 'Cancelled', confirmBy: null });

  await srv.press('Confirm reservation');

  await sees(() => expect(srv.panel().textContent).toContain('Somebody has just changed this reservation'));
  expect(srv.panel().textContent).toContain('Cancelled');
  expect(srv.state.writes).toHaveLength(1);
});

it('handles definitive refusal (hold.expired) and temporary refusal (503) with proper identity rules', async () => {
  const srv = createReservationServer(makeRow());
  await srv.application(`/reservations/${STAY_1}`);
  srv.state.answers.push(refusal(503, 'operation.try-again'));

  await srv.press('Confirm reservation');
  await sees(() => expect(srv.panel().textContent).toContain('Could not confirm the reservation'));

  // Temporary refusal keeps the same identity on retry.
  srv.state.answers.push(refusal(409, 'hold.expired'));
  await new Promise((r) => setTimeout(r, 800));
  await srv.press('Confirm reservation');

  await sees(() => expect(srv.panel().textContent).toContain('Time ran out'));
  expect(srv.operationIds()).toHaveLength(2);
  expect(srv.operationIds()[1]).toBe(srv.operationIds()[0]);
});

it('recovers after lost answer and reload without automatic write, even with misleading present state, and detects changed-since (N3, N4, E3)', async () => {
  const srv = createReservationServer(makeRow());
  await srv.application(`/reservations/${STAY_1}`);
  srv.state.answers.push((path, body) => srv.applyLost(path, body));

  await srv.press('Confirm reservation');
  await sees(() => expect(srv.panel().textContent).toContain('Could not confirm the reservation'));

  // Colleague proposes new dates after our confirm succeeded — present state is misleading!
  srv.colleagueChange(STAY_1, { proposal: { start: '2099-01-15', end: '2099-01-18', confirmBy: new Date(Date.now() + 600_000).toISOString() } });

  await srv.reload();
  // No automatic write on reload (AC30).
  expect(srv.state.writes).toHaveLength(1);
  expect(screen.getByText('We do not know whether “Confirm reservation” was done')).toBeTruthy();

  await srv.press('Try again');

  // Same operationId replayed, equal response without `replayed`, version differs from present -> changed-since (N4).
  expect(srv.operationIds()).toEqual([srv.operationIds()[0], srv.operationIds()[0]]);
  await sees(() => expect(screen.getByText('This was done. It has been changed since.')).toBeTruthy());
  expect(document.body.textContent).not.toContain('The room is reserved');
});

it('reports failure above the list when left while running, and survives resize', async () => {
  const srv = createReservationServer(makeRow());
  const layout = resizableWindow();
  const { router } = await srv.application(`/reservations/${STAY_1}`);
  const finish = srv.later();

  await srv.press('Confirm reservation');
  await layout.becomePhone();
  await router.navigate({ to: '/reservations' });
  await settle();

  await finish({ status: 500, body: {} });

  await sees(() => expect(toldFailures()).toEqual(['Could not confirm the reservationA 101, 10 – 13 Jan 2099']));
});

it('triggers sign-in on 401 and keeps unfinished operation, and waits when rights are unknown (N8)', async () => {
  const srv = createReservationServer(makeRow());
  await srv.application(`/reservations/${STAY_1}`);
  srv.state.answers.push({ status: 401, body: {} });

  await srv.press('Confirm reservation');
  expect(signIn).toHaveBeenCalled();

  // Reload while reservations/my-rights fails (rights unknown): Try again is hidden, actions are hidden.
  srv.state.reservationRightsFail = true;
  await srv.reload();

  expect(screen.queryByText('We do not know whether “Confirm reservation” was done')).toBeNull();
  expect(screen.queryByRole('button', { name: 'Confirm reservation' })).toBeNull();
  expect(srv.panel().textContent).toContain('Could not load the reservations');
  expect(srv.state.writes).toHaveLength(1);
});

it('forgets unfinished operation when read right is lost (N8)', async () => {
  const srv = createReservationServer(makeRow());
  await srv.application(`/reservations/${STAY_1}`);
  srv.state.answers.push({ status: 0, body: {} });
  await srv.press('Confirm reservation');

  srv.state.reservationPermissions = [];
  srv.state.readFails = 403;
  await srv.reload();

  expect(screen.queryByText('We do not know whether “Confirm reservation” was done')).toBeNull();
});
