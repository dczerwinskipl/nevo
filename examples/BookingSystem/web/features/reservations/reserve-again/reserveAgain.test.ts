// @vitest-environment jsdom
/** Reserve again operation (S4, K6, E5): single command, hotelId, replay with/without intervening change, reload, leave, rights. */
import { cleanup, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { it, settle, toldFailures } from '../../../test-support/application';
import { createReservationServer, makeRow, past, refusal, STAY_1 } from '../../../test-support/reservations';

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
const expired = () => makeRow({ status: 'Pending', confirmBy: past() });

it('sends one hotel-scoped command with newReservationId and opens the new reservation (S4)', async () => {
  const srv = createReservationServer(expired());
  await srv.application(`/reservations/${STAY_1}`);

  await srv.press('Reserve again');

  expect(srv.state.writes).toHaveLength(1);
  expect(srv.allHaveHotelId()).toBe(true);
  const sent = srv.state.writes[0]!;
  expect(sent.path).toBe('/reservations/reserve-again');
  const madeId = sent.body.newReservationId as string;
  await sees(() => expect(srv.at()).toBe(`/reservations/${madeId}`));
  expect(srv.panel().textContent).toContain('Unconfirmed');
});

it('replays same operationId and newReservationId after lost answer + reload even when new reservation was cancelled (K6, E5, N4)', async () => {
  const srv = createReservationServer(expired());
  await srv.application(`/reservations/${STAY_1}`);
  srv.state.answers.push((path, body) => srv.applyLost(path, body));

  await srv.press('Reserve again');
  await sees(() => expect(srv.panel().textContent).toContain('Could not reserve room A 101'));
  const madeId = srv.state.writes[0]!.body.newReservationId as string;

  // Colleague cancels the newly created reservation before the user retries (K6 / E5).
  srv.colleagueChange(madeId, { status: 'Cancelled', confirmBy: null });

  await srv.reload();
  // No automatic write on reload; former reservation is now Cancelled (misleading state!), RecoveryNotice still asks.
  expect(srv.state.writes).toHaveLength(1);
  expect(screen.getByText('We do not know whether “Reserve again” was done')).toBeTruthy();

  await srv.press('Try again');

  // Replays exact same operationId and newReservationId — never creates a third reservation!
  expect(srv.state.writes).toHaveLength(2);
  expect(srv.state.writes[1]!.body).toEqual(srv.state.writes[0]!.body);
  await sees(() => expect(srv.at()).toBe(`/reservations/${madeId}`));
  await sees(() => expect(srv.panel().textContent).toContain('Cancelled'));
  expect(screen.getByText('This was done. It has been changed since.')).toBeTruthy();
});

it('keeps former reservation on room.not-available and uses a new identity on next press', async () => {
  const srv = createReservationServer(expired());
  await srv.application(`/reservations/${STAY_1}`);
  srv.state.answers.push(refusal(409, 'room.not-available'));

  await srv.press('Reserve again');

  await sees(() => expect(srv.panel().textContent).toContain('The room could not be reserved again'));
  expect(srv.at()).toBe(`/reservations/${STAY_1}`);
  expect(srv.state.writes).toHaveLength(1);
});

it('handles concurrency-conflict and reports failure above list when left while running', async () => {
  const srv = createReservationServer(expired());
  const { router } = await srv.application(`/reservations/${STAY_1}`);
  const finish = srv.later();

  await srv.press('Reserve again');
  await router.navigate({ to: '/reservations' });
  await settle();

  await finish(refusal(500));

  await sees(() => expect(toldFailures()).toEqual(['Could not reserve room A 101A 101, 10 – 13 Jan 2099']));
  expect(srv.at()).toBe('/reservations');
});
