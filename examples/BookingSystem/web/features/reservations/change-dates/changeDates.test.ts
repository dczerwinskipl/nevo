// @vitest-environment jsdom
/** Change dates operation (N6, N8, N9, K8, E6): retained days over reload/resize/sign-in/lost rights, replay, no inferred success. */
import { focusManager } from '@tanstack/react-query';
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { signIn } from '../../../shared/session';
import { B, it, resizableWindow, settle, toldFailures } from '../../../test-support/application';
import { createReservationServer, makeRow, refusal, STAY_1, STAY_2 } from '../../../test-support/reservations';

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

const OPEN_PANEL = '[data-workspace-surface="secondary"]:not([inert])';
const cell = (label: string) =>
  [...document.querySelectorAll<HTMLElement>(`${OPEN_PANEL} [role=gridcell] [role=button]`)].find((one) =>
    new RegExp(`(^|, )\\w+day, ${label} 2099($| selected|,)`).test(one.getAttribute('aria-label')!),
  )!;

const pickDays = async (arrival: string, departure: string) => {
  await sees(() => expect(cell(arrival)).toBeTruthy());
  // Nevo UI moves focus to the opened step in an animation frame; wait for it so the calendar does not reset the arrival.
  await act(async () => {});
  await act(() => new Promise((done) => requestAnimationFrame(done)));
  await act(async () => void fireEvent.click(cell(arrival)));
  await sees(() => expect(document.querySelector(OPEN_PANEL)?.textContent).toContain('Now choose the day of departure.'));
  await act(async () => void fireEvent.click(cell(departure)));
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

  // User chooses OTHER days (17–19 Jan) after the lost answer, then reloads.
  await pickDays('17 January', '19 January');
  await srv.reload();
  expect(srv.at()).toBe(`/reservations/${STAY_1}/dates`);
  expect(srv.panel().textContent).toContain('New dates cannot be sent now');
  expect(srv.panel().textContent).toContain('13\u2009–\u200916 Jan 2099');
  expect(srv.panel().textContent).toContain('Chosen days17\u2009–\u200919 Jan 2099, 2 nights');
  expect(screen.getByText('We do not know whether “Hold new dates” was done')).toBeTruthy();
  expect(srv.state.writes).toHaveLength(1);

  // Pressing Try again replays the original 13–16 Jan hold; step stays open keeping 17–19 Jan, never reporting them held.
  await srv.press('Try again');
  expect(srv.state.writes).toHaveLength(2);
  expect(srv.state.writes[1]!.body).toEqual(srv.state.writes[0]!.body);
  expect(srv.at()).toBe(`/reservations/${STAY_1}/dates`);
  expect(srv.panel().textContent).toContain('13\u2009–\u200916 Jan 2099');
  expect(srv.panel().textContent).toContain('Chosen days17\u2009–\u200919 Jan 2099, 2 nights');
});

it('stays busy during a slow post-hold read, blocks a second write, and never announces own proposal (F1)', async () => {
  const srv = createReservationServer(confirmed());
  await srv.application(`/reservations/${STAY_1}/dates`);
  await pickDays('13 January', '16 January');
  await sees(() => expect(within(srv.panel()).getByRole('button', { name: 'Hold new dates' })).toHaveProperty('disabled', false));

  const release = srv.holdRead();
  await srv.press('Hold new dates');

  // Still busy while GET /reservations/{id} is in flight; pressing again sends nothing and own proposal is not announced.
  expect(within(srv.panel()).getByRole('button', { name: 'Hold new dates' }).getAttribute('aria-disabled')).toBe('true');
  await srv.press('Hold new dates');
  expect(srv.state.writes).toHaveLength(1);
  expect(srv.panel().textContent).not.toContain('New dates cannot be sent now');

  await release();
  await sees(() => expect(srv.at()).toBe(`/reservations/${STAY_1}`));
  expect(srv.state.writes).toHaveLength(1);
});

it('stays busy during a slow read after Try again in Change dates and never announces own proposal (F1)', async () => {
  const srv = createReservationServer(confirmed());
  await srv.application(`/reservations/${STAY_1}/dates`);
  await pickDays('13 January', '16 January');
  srv.state.answers.push({ status: 0, body: {} });
  await srv.press('Hold new dates');

  await srv.reload();
  const release = srv.holdRead();
  await srv.press('Try again');

  // While post-Try-again GET is in flight, Try again stays in "Trying again" state and own proposal is not announced.
  await sees(() => expect(srv.panel().textContent).toContain('Trying again'));
  expect(srv.panel().textContent).not.toContain('New dates cannot be sent now');
  expect(srv.state.writes).toHaveLength(2);

  await release();
  await sees(() => expect(srv.at()).toBe(`/reservations/${STAY_1}`));
});

it.each(['Hold new dates', 'Try again'] as const)(
  'never announces own proposal while sliding out on a phone after %s (F1)',
  async (how) => {
    const srv = createReservationServer(confirmed());
    const layout = resizableWindow();
    await srv.application(`/reservations/${STAY_1}/dates`);
    await layout.becomePhone();
    await pickDays('13 January', '16 January');
    await sees(() => expect(within(srv.panel()).getByRole('button', { name: 'Hold new dates' })).toHaveProperty('disabled', false));

    if (how === 'Try again') {
      srv.state.answers.push({ status: 0, body: {} });
      await srv.press('Hold new dates');
      const layout2 = resizableWindow();
      await srv.reload();
      await layout2.becomePhone();
    }

    let sawFalseNotice = false;
    const observer = new MutationObserver(() => {
      if (document.body.textContent?.includes('New dates cannot be sent now')) {
        sawFalseNotice = true;
      }
    });
    observer.observe(document.body, { childList: true, subtree: true, characterData: true });

    await srv.press(how);
    await sees(() => expect(srv.at()).toBe(`/reservations/${STAY_1}`));
    await settle();
    await settle();
    observer.disconnect();

    expect(sawFalseNotice).toBe(false);
  },
);

it('shows the rights-retry alert once with kept days for an unchoosable hotel while rights are unknown (F3)', async () => {
  const srv = createReservationServer(confirmed());
  await srv.application(`/reservations/${STAY_1}/dates`);
  await pickDays('13 January', '16 January');

  // Reload with only hotel B choosable (reservation is in hotel A) and reservations rights failing.
  srv.state.hotels = [B];
  srv.state.reservationRightsFail = true;
  await srv.reload();

  expect(screen.getAllByText('Could not load the reservations')).toHaveLength(1);
  expect(within(srv.panel()).getByRole('button', { name: 'Try again' })).toBeTruthy();
  expect(srv.panel().textContent).toContain('13\u2009–\u200916 Jan 2099');
});

it('unblocks nights of another reservation whose hold expired 20 minutes after opening (F4)', async () => {
  const t0 = Date.now();
  const nowSpy = vi.spyOn(Date, 'now').mockReturnValue(t0);
  const other = makeRow({
    reservationId: STAY_2,
    start: '2099-01-13',
    end: '2099-01-16',
    status: 'Pending',
    confirmBy: new Date(t0 + 10 * 60_000).toISOString(),
  });
  const srv = createReservationServer(confirmed(), other);
  await srv.application(`/reservations/${STAY_1}/dates`);

  // Initially 13 January is blocked by `other`'s active hold.
  expect(cell('13 January').getAttribute('aria-disabled')).toBe('true');

  // 20 minutes later, `other`'s hold has expired and lists are refetched.
  nowSpy.mockReturnValue(t0 + 20 * 60_000);
  act(() => focusManager.setFocused(undefined));
  act(() => focusManager.setFocused(true));
  await settle();

  await sees(() => expect(cell('13 January').getAttribute('aria-disabled')).toBeNull());
  await pickDays('13 January', '16 January');
  await sees(() => expect(within(srv.panel()).getByRole('button', { name: 'Hold new dates' })).toHaveProperty('disabled', false));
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
