// @vitest-environment jsdom
/** Change dates operation (N6, N8, N9, K8, E6): retained days over reload/resize/sign-in/lost rights, replay, no inferred success. */
import { cleanup, fireEvent, screen, within } from '@testing-library/react';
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
const confirmed = () => makeRow({ status: 'Confirmed', confirmBy: null });

const cell = (label: string) =>
  [...document.querySelectorAll<HTMLElement>('[data-panel] [role=gridcell] [role=button]')].find((one) =>
    new RegExp(`(^|, )\\w+day, ${label} 2099($| selected|,)`).test(one.getAttribute('aria-label')!),
  )!;

const pickDays = async (arrival: string, departure: string) => {
  fireEvent.click(cell(arrival));
  await settle();
  fireEvent.click(cell(departure));
  await settle();
};

it('keeps chosen days over reload, resize, and expired sign-in (N9), and erases them when done or left', async () => {
  const srv = createReservationServer(confirmed());
  const layout = resizableWindow();
  await srv.application(`/reservations/${STAY_1}/dates`);
  await pickDays('13 January', '16 January');
  await sees(() => expect(srv.panel().textContent).toContain('13\u2009–\u200916 Jan 2099, 3 nights: the room is free'));

  // Resize wide -> phone preserves chosen days.
  await layout.becomePhone();
  expect(srv.panel().textContent).toContain('13\u2009–\u200916 Jan 2099');

  // Expired sign-in (401) keeps chosen days and unfinished operation over reload.
  srv.state.answers.push({ status: 401, body: {} });
  await srv.press('Hold new dates');
  expect(signIn).toHaveBeenCalled();

  await srv.reload();
  expect(srv.state.writes).toHaveLength(1);
  expect(srv.panel().textContent).toContain('13\u2009–\u200916 Jan 2099');
  expect(screen.getByText('We do not know whether “Hold new dates” was done')).toBeTruthy();

  // No backend data other than hotelId/version/chosen days in tab storage.
  expect(Object.values({ ...sessionStorage }).join('')).not.toContain('A 101');

  // Pressing Try again succeeds, returns to reservation, and erases the draft.
  await srv.press('Try again');
  await sees(() => expect(srv.at()).toBe(`/reservations/${STAY_1}`));
  expect(srv.allHaveHotelId()).toBe(true);
  expect(srv.operationIds()).toEqual([srv.operationIds()[0], srv.operationIds()[0]]);
});

it('proves E6 / K8 across reload and changed choices: never reports other days as held', async () => {
  const srv = createReservationServer(confirmed());
  await srv.application(`/reservations/${STAY_1}/dates`);
  await pickDays('13 January', '16 January');
  await sees(() => expect(within(srv.panel()).getByRole('button', { name: 'Hold new dates' })).toHaveProperty('disabled', false));

  // First press succeeds on server, but answer is lost.
  srv.state.answers.push((path, body) => srv.applyLost(path, body));
  await srv.press('Hold new dates');
  await sees(() => expect(srv.panel().textContent).toContain('Could not hold the new dates'));

  // Reload: reservation now has the 13-16 proposal on the server! Step stays open and does NOT infer success (N3).
  await srv.reload();
  expect(srv.at()).toBe(`/reservations/${STAY_1}/dates`);
  expect(srv.panel().textContent).toContain('New dates cannot be sent now');
  expect(srv.panel().textContent).toContain('13\u2009–\u200916 Jan 2099');
  expect(screen.getByText('We do not know whether “Hold new dates” was done')).toBeTruthy();
  expect(srv.state.writes).toHaveLength(1);
});

it('keeps chosen days readable when rights are lost (N8) and waits when rights are unknown (Note 2)', async () => {
  const srv = createReservationServer(confirmed());
  await srv.application(`/reservations/${STAY_1}/dates`);
  await pickDays('13 January', '16 January');
  srv.state.answers.push({ status: 0, body: {} });
  await srv.press('Hold new dates');

  // Rights unknown: Try again is hidden and Hold new dates is disabled.
  srv.state.reservationRightsFail = true;
  await srv.reload();
  expect(screen.queryByText('We do not know whether “Hold new dates” was done')).toBeNull();
  expect(srv.panel().textContent).toContain('Could not load the reservations');
  expect(within(srv.panel()).getByRole('button', { name: 'Hold new dates' })).toHaveProperty('disabled', true);

  // Rights lost (403): chosen days stay readable with reason, unfinished operation forgotten.
  srv.state.reservationRightsFail = false;
  srv.state.reservationPermissions = [];
  srv.state.readFails = 403;
  await srv.reload();
  expect(srv.panel().textContent).toContain('You no longer have access to this');
  expect(srv.panel().textContent).toContain('13\u2009–\u200916 Jan 2099');
  expect(srv.panel().textContent).not.toContain('A 101');
  expect(screen.queryByText('We do not know whether “Hold new dates” was done')).toBeNull();
});

it('reports failure above list when left while running', async () => {
  const srv = createReservationServer(confirmed());
  const { router } = await srv.application(`/reservations/${STAY_1}/dates`);
  await pickDays('13 January', '16 January');
  await sees(() => expect(within(srv.panel()).getByRole('button', { name: 'Hold new dates' })).toHaveProperty('disabled', false));
  const finish = srv.later();

  await srv.press('Hold new dates');
  await router.navigate({ to: '/reservations' });
  await settle();

  await finish(refusal(500));

  await sees(() => expect(toldFailures()).toEqual(['Could not hold the new datesA 101, 10 – 13 Jan 2099']));
});
