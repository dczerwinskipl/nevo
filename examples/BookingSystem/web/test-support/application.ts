/** For tests: the whole application in jsdom, in a wide window, with the network replaced. */
import { QueryClientProvider } from '@tanstack/react-query';
import { RouterProvider, type AnyRouter } from '@tanstack/react-router';
import { act, render } from '@testing-library/react';
import { createElement, StrictMode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { vi } from 'vitest';

import { createI18n } from '../shared/i18n';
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
    module === 'rooms' ? /^(rooms|hotels)\./.test(permission) : permission.startsWith(`${module}.`),
  ).map((permission) => ({ permission, allHotels: false, hotels: [A, B] })),
});

const room = (roomId: string, hotelId: string, name: string) => ({
  roomId,
  hotelId,
  name,
  capacity: 2,
  status: 'Active',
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
    path === '/hotels'
      ? [
          { hotelId: A, name: 'Hotel A' },
          { hotelId: B, name: 'Hotel B' },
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

/** jsdom lays nothing out: every element is as wide as a window in which the panel stands beside the list. */
export function wideWindow(width = 1440) {
  replies = undefined;
  vi.stubGlobal('XMLHttpRequest', Network);
  vi.stubGlobal('scrollTo', () => {});
  vi.stubGlobal('CSS', { escape: (value: string) => value });
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: false,
    media: query,
    addEventListener() {},
    removeEventListener() {},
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

/** A moment in which requests answer, Nevo UI moves and the address follows. */
export const settle = () => act(() => new Promise((done) => setTimeout(done, 150)));

export async function open(address: string, router: () => AnyRouter) {
  // As `index.html` says: addresses of files and requests start at the root.
  if (!document.querySelector('base')) {
    document.head.append(Object.assign(document.createElement('base'), { href: '/' }));
  }
  window.history.replaceState(null, '', address);
  const created = router();
  const i18n = createI18n(messages);
  await i18n.changeLanguage('en');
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
