// @vitest-environment jsdom
/** Withdraw-change ("Keep present dates") operation: done, conflict, unknown, replay with/without intervening change, leave, reload, rights. */
import { cleanup, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { it, settle, toldFailures } from '../../../test-support/application';
import { createReservationServer, makeRow, refusal, soon, STAY_1 } from '../../../test-support/reservations';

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
const withProposal = () =>
  makeRow({
    status: 'Confirmed',
    confirmBy: null,
    proposal: { start: '2099-01-13', end: '2099-01-16', confirmBy: soon() },
  });

it('withdraws proposal in one request with hotelId and version, notifies, and focuses state', async () => {
  const srv = createReservationServer(withProposal());
  await srv.application(`/reservations/${STAY_1}`);
  await new Promise((r) => setTimeout(r, 800));

  await srv.press('Keep present dates');

  await sees(() => expect(srv.panel().textContent).toContain('Confirmed'));
  expect(srv.state.writes).toHaveLength(1);
  expect(srv.allHaveHotelId()).toBe(true);
  expect(srv.state.writes[0]!.path).toBe('/reservations/withdraw-change');
  expect(document.body.textContent).toContain('The present dates stay');
  await sees(() => expect(document.activeElement?.hasAttribute('data-panel-state')).toBe(true));
});

it('handles conflict when colleague changed proposal', async () => {
  const srv = createReservationServer(withProposal());
  await srv.application(`/reservations/${STAY_1}`);
  srv.colleagueChange(STAY_1, { status: 'Cancelled', proposal: null });

  await srv.press('Keep present dates');

  await sees(() => expect(srv.panel().textContent).toContain('Somebody has just changed this reservation'));
  expect(srv.panel().textContent).toContain('Cancelled');
  expect(srv.state.writes).toHaveLength(1);
});

it('replays after lost answer and reload, and detects changed-since when colleague changed after it (N3, N4)', async () => {
  const srv = createReservationServer(withProposal());
  await srv.application(`/reservations/${STAY_1}`);
  srv.state.answers.push((path, body) => srv.applyLost(path, body));

  await srv.press('Keep present dates');
  await sees(() => expect(srv.panel().textContent).toContain('Could not change the reservation'));

  // Colleague cancels after withdrawal succeeded.
  srv.colleagueChange(STAY_1, { status: 'Cancelled', proposal: null });

  await srv.reload();
  expect(srv.state.writes).toHaveLength(1);
  expect(screen.getByText('We do not know whether “Keep present dates” was done')).toBeTruthy();

  await srv.press('Try again');

  expect(srv.operationIds()).toEqual([srv.operationIds()[0], srv.operationIds()[0]]);
  await sees(() => expect(screen.getByText('This was done. It has been changed since.')).toBeTruthy());
});

it('reports failure above list when left while running', async () => {
  const srv = createReservationServer(withProposal());
  const { router } = await srv.application(`/reservations/${STAY_1}`);
  const finish = srv.later();

  await srv.press('Keep present dates');
  await router.navigate({ to: '/reservations' });
  await settle();

  await finish(refusal(500));

  await sees(() => expect(toldFailures()).toEqual(['Could not change the reservationA 101, 10 – 13 Jan 2099']));
});
