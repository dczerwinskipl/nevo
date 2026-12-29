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
const FIRST = 'Could not save the roomA 101';
const SECOND = 'Could not save the roomA 102';

/** What the layout says about the size of every element. */
function wideWindowAt(size: number) {
  vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(size);
  vi.spyOn(HTMLElement.prototype, 'offsetWidth', 'get').mockReturnValue(size);
  vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 0, size, 800));
}

async function becomePhone() {
  width = 375;
  wideWindowAt(width);
  await act(async () => observed.forEach((tell) => tell()));
  await settle();
}

/** jsdom scrolls nothing. Here every element was left scrolled down, also one that is built later. */
let positions: WeakMap<Element, number>;
function scrolledDown() {
  positions = new WeakMap();
  vi.spyOn(Element.prototype, 'scrollTop', 'get').mockImplementation(function (this: Element) {
    return positions.get(this) ?? 500;
  });
  vi.spyOn(Element.prototype, 'scrollTop', 'set').mockImplementation(function (this: Element, top: number) {
    positions.set(this, top);
  });
}
const around = (element: Element) => {
  const all: Element[] = [];
  for (let one = element.parentElement; one; one = one.parentElement) {
    all.push(one);
  }

  return all;
};
/** The positions of all that scrolls an element, each one once. */
const positionsAround = (element: Element) => [...new Set(around(element).map((one) => one.scrollTop))];
const scrollAgain = (element: Element) => around(element).forEach((one) => (one.scrollTop = 500));
/** The messages together: what stands around them is what scrolls. */
const message = () => document.querySelector('[data-failure]')!.parentElement!;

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
      'Could not save the roomA 102Hotel A',
      'Could not save the roomA 101Hotel A',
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

  it('bring a scrolled list to its top when a new one comes, and leave the focus and the panel', async () => {
    scrolledDown();
    const app = await open(room(ROOM_1), createBookingRouter);
    await rename('One');
    await act(() => app.router.navigate({ to: '/rooms/$roomId', params: { roomId: ROOM_2 } }));
    await settle();
    await rename('Two');
    screen.getByLabelText('Room name').focus();
    const focused = document.activeElement;

    await fail(0);

    expect(positionsAround(message())).toEqual([0]);
    expect(positionsAround(panel()!.querySelector('[data-panel]')!)).toContain(500);
    expect(document.activeElement).toBe(focused);

    await act(() => app.router.navigate({ to: '/rooms' }));
    await settle();
    scrollAgain(message());
    screen.getByRole('button', { name: 'Close' }).focus();
    await fail(1);

    expect(toldFailures()).toEqual([SECOND, FIRST]);
    expect(positionsAround(message())).toEqual([0]);
    expect(document.activeElement).toBe(screen.getAllByRole('button', { name: 'Close' })[1]);
  });

  it('do not scroll a list for a failure that was told before', async () => {
    scrolledDown();
    const { router } = await twoFailures();

    scrollAgain(message());
    fireEvent.click(screen.getAllByRole('button', { name: 'Close' })[0]!);
    expect(positionsAround(message())).toEqual([500]);

    await act(() => router.navigate({ to: '/reservations' }));
    await settle();
    await act(async () => observed.forEach((tell) => tell()));

    expect(positionsAround(message())).toEqual([500]);
  });

  it('bring the list of a phone to its top once the panel over it is closed', async () => {
    scrolledDown();
    // A phone does not draw the list under an open panel.
    vi.spyOn(HTMLElement.prototype, 'getClientRects').mockImplementation(function (this: HTMLElement) {
      return (this.closest('.hidden') ? [] : [new DOMRect()]) as never;
    });
    const app = await open(room(ROOM_1), createBookingRouter);
    await rename('One');
    await act(() => app.router.navigate({ to: '/rooms/$roomId', params: { roomId: ROOM_2 } }));
    await settle();
    await becomePhone();
    await fail(0);
    expect(message().closest('.hidden')).not.toBeNull();
    expect(positionsAround(message())).toContain(500);

    await act(() => app.router.navigate({ to: '/rooms' }));
    await settle();
    await act(async () => observed.forEach((tell) => tell()));

    expect(positionsAround(message())).toEqual([0]);
  });

  it('keep the list of a phone at its top while the way back moves it, until the user does something', async () => {
    scrolledDown();
    const app = await open(room(ROOM_1), createBookingRouter);
    await rename('One');
    await act(() => app.router.navigate({ to: '/rooms/$roomId', params: { roomId: ROOM_2 } }));
    await settle();
    await becomePhone();
    await fail(0);
    await act(() => app.router.navigate({ to: '/rooms' }));
    await settle();
    expect(positionsAround(message())).toEqual([0]);

    // The router or the focus on the row that opened the panel.
    scrollAgain(message());
    fireEvent.scroll(message().parentElement!);
    expect(positionsAround(message())).toEqual([0]);

    fireEvent.pointerDown(message());
    scrollAgain(message());
    fireEvent.scroll(message().parentElement!);
    expect(positionsAround(message())).toEqual([500]);
  });

  it('do not count a list that is drawn under an arriving panel as seen', async () => {
    scrolledDown();
    const app = await open(room(ROOM_1), createBookingRouter);
    await rename('One');
    await act(() => app.router.navigate({ to: '/rooms/$roomId', params: { roomId: ROOM_2 } }));
    await settle();
    await becomePhone();
    await fail(0);
    // As while the panel arrives: the list has a size, and the panel is the active surface.
    expect(message().getClientRects()).not.toHaveLength(0);
    expect(message().closest('[data-workspace-active="false"]')).not.toBeNull();
    expect(positionsAround(message())).toContain(500);

    await act(() => app.router.navigate({ to: '/rooms' }));
    await settle();

    expect(positionsAround(message())).toEqual([0]);
  });

  it('do not take a failure of a panel that was only built again for the other layout', async () => {
    await open(room(ROOM_1), createBookingRouter);
    await rename('One');
    const former = panel()!.querySelector('[data-panel]');

    await becomePhone();
    // The test means nothing unless the panel really is another one.
    expect(panel()!.querySelector('[data-panel]')).not.toBe(former);
    await fail(0);

    expect(panel()!.textContent).toContain('Could not save the room');
    expect(toldFailures()).toEqual([]);
  });
});
