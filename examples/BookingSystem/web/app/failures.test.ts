// @vitest-environment jsdom
/** The failures above the list: of actions whose panels were left, in the whole application. */
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { open, replyWith, ROOM_1, ROOM_2, settle, toldFailures, wideWindow, type Reply } from '../test-support/application';
import { createBookingRouter } from './router';

vi.mock('../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

/** The writes wait until the test fails them. */
let waiting: (() => void)[];
/** What the layout measures, to make the window a phone while the application is open. */
let observed: Set<() => void>;
let width: number;

beforeEach(() => {
  localStorage.clear();
  wideWindow();
  Element.prototype.scrollIntoView = () => {};
  waiting = [];
  width = 1440;
  observed = new Set();
  vi.stubGlobal(
    'ResizeObserver',
    class {
      private readonly targets: Element[] = [];
      private readonly tell = () =>
        this.targets.forEach((target) =>
          this.changed([{ target, contentRect: { width, height: 800 } } as ResizeObserverEntry], this),
        );
      constructor(private readonly changed: ResizeObserverCallback) {}
      observe(target: Element) {
        this.targets.push(target);
        observed.add(this.tell);
        this.tell();
      }
      unobserve() {}
      disconnect() {
        observed.delete(this.tell);
      }
    },
  );
  replyWith((_, { method }) =>
    method === 'POST'
      ? new Promise<Extract<Reply, { body: unknown }>>((done) =>
          waiting.push(() => done({ status: 500, body: {} })),
        )
      : undefined,
  );
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const panel = () => document.querySelector<HTMLElement>('[data-workspace-surface="secondary"]:not([inert])');
// Each click somewhere else than the one before: not the second click of a double click.
let height = 0;
const rename = async (name: string) => {
  fireEvent.change(screen.getByLabelText('Room name'), { target: { value: name } });
  fireEvent.click(screen.getByRole('button', { name: 'Save changes' }), { detail: 1, clientY: (height += 100) });
  await settle();
};
const fail = async (index: number) => {
  await act(async () => waiting[index]!());
  await settle();
};
const room = (roomId: string) => `/rooms/${roomId}`;
const FIRST = 'Could not save the roomA 101Close';
const SECOND = 'Could not save the roomA 102Close';

/** Two saves, each left before its answer, the first room's answer first. */
async function twoFailures() {
  const app = await open(room(ROOM_1), createBookingRouter);
  await rename('One');
  await act(() => app.router.navigate({ to: '/rooms/$roomId', params: { roomId: ROOM_2 } }));
  await settle();
  await rename('Two');
  await act(() => app.router.navigate({ to: '/rooms' }));
  await settle();
  await fail(0);
  await fail(1);

  return app;
}

describe('the failures above the list', () => {
  it('stand with the newest first and stay in another place and another hotel', async () => {
    const { router } = await twoFailures();
    expect(toldFailures()).toEqual([SECOND, FIRST]);
    // No code of the frame around the pages is written on the screen.
    expect(document.body.textContent).not.toContain('//');

    await act(() => router.navigate({ to: '/reservations' }));
    await settle();
    expect(toldFailures()).toEqual([SECOND, FIRST]);

    fireEvent.keyDown(screen.getByRole('combobox', { name: /Change hotel/ }), { key: 'Enter' });
    await settle();
    fireEvent.keyDown(screen.getByRole('option', { name: 'Hotel B' }), { key: 'Enter' });
    await settle();

    // Now they are about another hotel than the chosen one, so they name theirs.
    expect(toldFailures()).toEqual([
      'Could not save the roomA 102Hotel AClose',
      'Could not save the roomA 101Hotel AClose',
    ]);
  });

  it('are closed one by one, and the focus stays in the page', async () => {
    await twoFailures();

    fireEvent.click(screen.getAllByRole('button', { name: 'Close' })[0]!);

    expect(toldFailures()).toEqual([FIRST]);
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Close' }));

    fireEvent.click(screen.getByRole('button', { name: 'Close' }));

    expect(toldFailures()).toEqual([]);
    expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1, name: 'Rooms' }));
  });

  it('are heard by a screen reader when they come', async () => {
    await twoFailures();

    expect(document.querySelector('[aria-live="assertive"]')?.textContent).toBe('Could not save the roomA 102Hotel A');
  });

  it('do not take a failure of a panel that was only built again for the other layout', async () => {
    await open(room(ROOM_1), createBookingRouter);
    await rename('One');
    const former = panel()!.querySelector('[data-panel]');

    width = 375;
    vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(width);
    vi.spyOn(HTMLElement.prototype, 'offsetWidth', 'get').mockReturnValue(width);
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 0, width, 800));
    await act(async () => observed.forEach((tell) => tell()));
    await settle();
    // The test means nothing unless the panel really is another one.
    expect(panel()!.querySelector('[data-panel]')).not.toBe(former);
    await fail(0);

    expect(panel()!.textContent).toContain('Could not save the room');
    expect(toldFailures()).toEqual([]);
  });
});
