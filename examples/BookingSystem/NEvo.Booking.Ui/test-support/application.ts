/**
 * For tests: the whole application in jsdom, in a wide window, with the network replaced. A test that opens it is made
 * with the `it` of this file.
 */
import { focusManager, QueryClientProvider } from '@tanstack/react-query';
import { RouterProvider, type AnyRouter } from '@tanstack/react-router';
import { act, cleanup, render } from '@testing-library/react';
import { createElement, StrictMode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { it as vitestIt, onTestFinished, vi } from 'vitest';

import { createI18n } from '../shared/i18n';
import { startSteps } from '../shared/step/steps';
import { messages } from '../app/messages';
import { createQueries } from '../app/queries';

export const A = '00000000-0000-0000-0000-00000000000a';
export const B = '00000000-0000-0000-0000-00000000000b';
export const ROOM_1 = '10000000-0000-0000-0000-000000000101';
export const ROOM_2 = '10000000-0000-0000-0000-000000000102';
export const ROOM_OF_B = '20000000-0000-0000-0000-000000000201';

const ALL = [
  'rooms.read',
  'rooms.manage',
  'hotels.manage',
  'availability.read',
  'reservations.read',
  'reservations.manage',
];

const rights = (module: string) => ({
  rights: ALL.filter((permission) =>
    module === 'room-management' ? /^(rooms|hotels)\./.test(permission) : permission.startsWith(`${module}.`),
  ).map((permission) => ({ permission, allHotels: false, hotels: [A, B] })),
});

const room = (roomId: string, hotelId: string, name: string) => ({
  roomId,
  hotelId,
  name,
  capacity: 2,
  status: 'Active',
  version: '00000000000000000000000000000001',
});

function answer(url: URL): unknown {
  const path = url.pathname.replace('/api', '');
  if (path.endsWith('/my-rights')) {
    return rights(path.split('/')[1]!);
  }
  if (path === '/reservations/find') {
    return { items: [], total: 0 };
  }
  const items =
    path === '/room-management/hotels'
      ? [
          { hotelId: A, name: 'Hotel A', version: '0000000000000000000000000000000a' },
          { hotelId: B, name: 'Hotel B', version: '0000000000000000000000000000000b' },
        ]
      : [room(ROOM_1, A, 'A 101'), room(ROOM_2, A, 'A 102'), room(ROOM_OF_B, B, 'B 201')].filter(
          (one) => one.hotelId === url.searchParams.get('hotelId'),
        );

  return { items, total: items.length };
}

/** What a test says about a request: an answer, one that comes later, or none ever. Status 0 is a lost connection. */
export type Reply = { status?: number; body: unknown } | Promise<{ status?: number; body: unknown }> | 'never';

export interface Sent {
  method: string;
  /** The parsed body of a write. */
  body: unknown;
}

let replies: ((url: URL, sent: Sent) => Reply | undefined) | undefined;

/** Answers some requests in place of the usual ones; `undefined` leaves a request to them. */
export const replyWith = (handler: typeof replies) => {
  replies = handler;
};

class Network {
  status = 200;
  readyState = 0;
  responseText = '';
  onloadend: (() => void) | null = null;
  private url!: URL;
  private method!: string;
  open(method: string, url: string) {
    this.method = method.toUpperCase();
    this.url = new URL(url, location.href);
  }
  setRequestHeader() {}
  getAllResponseHeaders = () => '';
  addEventListener() {}
  abort() {}
  send(body?: string) {
    const sent = { method: this.method, body: body ? (JSON.parse(body) as unknown) : undefined };
    const reply = replies?.(this.url, sent) ?? { body: sent.method === 'GET' ? answer(this.url) : {} };
    if (reply === 'never') {
      return;
    }
    void Promise.resolve(reply).then(({ status = 200, body }) => {
      this.status = status;
      this.readyState = 4;
      this.responseText = JSON.stringify(body);
      this.onloadend?.();
    });
  }
}

/** The width of the window, and who asked to hear when it changes what a media query says. */
let windowWidth = 1440;
const queries = new Set<() => void>();

/** Only `max-width` is told by the width; every other query does not match. */
const matches = (query: string) => {
  const max = /^\(max-width: ([\d.]+)px\)$/.exec(query)?.[1];

  return max !== undefined && windowWidth <= Number(max);
};

/** jsdom lays nothing out: every element is as wide as the window, by default one with the panel beside the list. */
export function wideWindow(width = 1440) {
  replies = undefined;
  windowWidth = width;
  queries.clear();
  vi.stubGlobal('XMLHttpRequest', Network);
  vi.stubGlobal('scrollTo', () => {});
  vi.stubGlobal('CSS', { escape: (value: string) => value });
  vi.stubGlobal('matchMedia', (query: string) => ({
    get matches() {
      return matches(query);
    },
    media: query,
    addEventListener(_: string, changed: () => void) {
      queries.add(changed);
    },
    removeEventListener(_: string, changed: () => void) {
      queries.delete(changed);
    },
  }));
  vi.stubGlobal(
    'ResizeObserver',
    class {
      constructor(private readonly changed: ResizeObserverCallback) {}
      observe(target: Element) {
        this.changed([{ target, contentRect: { width, height: 800 } } as ResizeObserverEntry], this);
      }
      unobserve() {}
      disconnect() {}
    },
  );
  vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(width);
  vi.spyOn(HTMLElement.prototype, 'offsetWidth', 'get').mockReturnValue(width);
  vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 0, width, 800));
  vi.spyOn(HTMLElement.prototype, 'getClientRects').mockReturnValue([new DOMRect()] as never);
}

/**
 * After `wideWindow()`: a window whose width can change while the application is open. Returns how to make it a phone,
 * which builds the panel again.
 */
export function resizableWindow() {
  let width = 1440;
  const observed = new Set<() => void>();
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
  /** What the layout measures, again: everything that watches a size is told. */
  const measure = () => act(async () => observed.forEach((tell) => tell()));

  return {
    measure,
    async becomePhone() {
      width = 375;
      windowWidth = width;
      act(() => queries.forEach((changed) => changed()));
      vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(width);
      vi.spyOn(HTMLElement.prototype, 'offsetWidth', 'get').mockReturnValue(width);
      vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 0, width, 800));
      await measure();
      await settle();
    },
  };
}

/** The failures that stand above the list, the newest first. */
export const toldFailures = () =>
  // The days of a period have thin spaces around the dash.
  [...document.querySelectorAll('[data-failure]')].map((one) => one.textContent!.replace(/\s/g, ' '));

/** Where the test made with `it` is. It is `ending` when Vitest is done with it, though its function may still run. */
let test: 'none' | 'running' | 'ending' = 'none';

const stopIfEnding = () => {
  if (test === 'ending') {
    throw new Error('This test is over: its function stops here.');
  }
};

/**
 * Vitest does not stop a test whose time is over: its function goes on beside the next test. It presses what that test
 * shows, and its `act` overlaps the other one's, after which React draws nothing more in the whole file. So the next test
 * waits until the function has ended. `open` and `settle` throw by then, and a wait for the screen fails on the empty one.
 */
function followed<A extends unknown[]>(body: (...args: A) => unknown) {
  return (...args: A) => {
    let ended: Promise<unknown> = Promise.resolve();
    test = 'running';
    // Runs after every `afterEach`. One that never ends fails here instead of going on unnoticed.
    onTestFinished(async () => {
      test = 'ending';
      await ended;
      // Again what the file cleaned up, as the function may have changed it meanwhile.
      cleanup();
      focusManager.setFocused(undefined);
      vi.restoreAllMocks();
      vi.unstubAllGlobals();
      // What one test left in the tab is not the next one's.
      window.sessionStorage.clear();
      test = 'none';
    }, 30_000);
    const result = body(...args);
    ended = Promise.resolve(result).catch(() => {});
    return result;
  };
}

type Make = (name: string, body: (...args: unknown[]) => unknown, timeout?: number) => void;
const follow =
  (make: unknown): Make =>
  (name, body, timeout) =>
    (make as Make)(name, followed(body), timeout);

/** `it` of Vitest for tests of the whole application, with `each` and `fails`. */
export const it = Object.assign(follow(vitestIt), {
  each: (cases: readonly unknown[]) => follow(vitestIt.each(cases)),
  fails: follow(vitestIt.fails),
}) as unknown as typeof vitestIt;

/** A moment in which requests answer, Nevo UI moves and the address follows. */
export const settle = async () => {
  stopIfEnding();
  await act(() => new Promise((done) => setTimeout(done, 150)));
  stopIfEnding();
};

export async function open(address: string, router: () => AnyRouter) {
  if (test === 'none') {
    throw new Error('Take `it` from test-support/application for a test that opens the application.');
  }
  stopIfEnding();
  // As `index.html` says: addresses of files and requests start at the root.
  if (!document.querySelector('base')) {
    document.head.append(Object.assign(document.createElement('base'), { href: '/' }));
  }
  window.history.replaceState(null, '', address);
  // As after the sign-in; opening the application again is a reload, which keeps what the tab holds.
  startSteps('test-owner');
  const created = router();
  const i18n = createI18n(messages);
  await i18n.changeLanguage('en');
  stopIfEnding();
  const application = createElement(
    I18nextProvider,
    { i18n },
    createElement(
      QueryClientProvider,
      { client: createQueries() },
      createElement(RouterProvider, { router: created } as never),
    ),
  );
  // As `main.tsx` has it: in development every effect runs twice.
  const view = render(createElement(StrictMode, null, application));
  await settle();
  await settle();

  return { view, router: created };
}
