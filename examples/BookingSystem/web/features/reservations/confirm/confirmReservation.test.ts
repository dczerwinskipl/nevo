// @vitest-environment jsdom
/** Confirm reservation operation: done, conflict, refusals, unknown, replay, changed-since, leave, resize, reload, rights. */
import { focusManager } from '@tanstack/react-query';
import { act, cleanup, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { signIn } from '../../../shared/session';
import { B, it, resizableWindow, settle, toldFailures } from '../../../test-support/application';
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

it('triggers sign-in on 401 and keeps unfinished operation, waits with Try again when rights are unknown (F2 / N8), and restores on retry', async () => {
  const srv = createReservationServer(makeRow());
  await srv.application(`/reservations/${STAY_1}`);
  srv.state.answers.push({ status: 401, body: {} });

  await srv.press('Confirm reservation');
  expect(signIn).toHaveBeenCalled();

  // Reload while only reservations/my-rights fails: Try again button is shown, actions and recovery are hidden.
  srv.state.reservationRightsFail = true;
  await srv.reload();

  expect(screen.queryByText('We do not know whether “Confirm reservation” was done')).toBeNull();
  expect(screen.queryByRole('button', { name: 'Confirm reservation' })).toBeNull();
  expect(srv.panel().textContent).toContain('Could not load the reservations');
  expect(within(srv.panel()).getByRole('button', { name: 'Try again' })).toBeTruthy();
  expect(srv.state.writes).toHaveLength(1);

  // Retry reading rights: actions and unfinished operation notice reappear, and nothing was sent.
  srv.state.reservationRightsFail = false;
  await srv.press('Try again');

  await sees(() => expect(screen.getByText('We do not know whether “Confirm reservation” was done')).toBeTruthy());
  expect(within(srv.panel()).getByRole('button', { name: 'Confirm reservation' })).toBeTruthy();
  expect(srv.state.writes).toHaveLength(1);
});

it('shows the rights-retry alert for a reservation of an unchoosable hotel while rights are unknown (F3)', async () => {
  const srv = createReservationServer(makeRow({ hotelId: B }));
  srv.state.hotels = [B];
  srv.state.reservationRightsFail = true;
  // User only has room rights for hotel A so hotel B cannot be chosen while reservations rights fail.
  srv.state.hotels = ['00000000-0000-0000-0000-00000000000a'];
  await srv.application(`/reservations/${STAY_1}`);

  await sees(() => expect(srv.panel().textContent).toContain('Could not load the reservations'));
  expect(within(srv.panel()).getByRole('button', { name: 'Try again' })).toBeTruthy();
});

it('shows accurate remaining time when a colleague proposes new dates 20 minutes after opening (F4)', async () => {
  const t0 = Date.now();
  const nowSpy = vi.spyOn(Date, 'now').mockReturnValue(t0);
  const srv = createReservationServer(makeRow({ status: 'Confirmed', confirmBy: null }));
  await srv.application(`/reservations/${STAY_1}`);

  // 20 minutes later, a colleague proposes new dates with 10 minutes left.
  const t20 = t0 + 20 * 60_000;
  nowSpy.mockReturnValue(t20);
  srv.colleagueChange(STAY_1, {
    proposal: { start: '2099-01-13', end: '2099-01-16', confirmBy: new Date(t20 + 10 * 60_000).toISOString() },
  });
  act(() => focusManager.setFocused(undefined));
  act(() => focusManager.setFocused(true));
  await settle();

  await sees(() => expect(srv.panel().textContent).toContain('New dates unconfirmed'));
  // Must show ~10 minutes (10:00 or 9:59), never 30:00 / 30:01 from the stale mount clock.
  expect(srv.panel().textContent).not.toMatch(/30:0[01]|29:5/);
  expect(srv.panel().textContent).toMatch(/10:00|9:59/);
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
