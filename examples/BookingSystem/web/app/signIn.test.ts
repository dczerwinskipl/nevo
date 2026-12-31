// @vitest-environment jsdom
import { beforeEach, expect, it, vi } from 'vitest';

import { http } from '../shared/api/http';
import { loadConfig } from '../shared/config';
import { ensureSession } from '../shared/session';
import { createQueries } from './queries';

const address = `${location.origin}/reservations?view=waiting&room=101`;
const replaceLocation = vi.fn<(url: string) => void>();
const at = (href: string) => vi.stubGlobal('location', { href, search: new URL(href).search, replace: replaceLocation });

/** The HTTP client asks through XMLHttpRequest; this one answers that the token is not accepted. */
class Unauthorized {
  status = 0;
  readyState = 0;
  onloadend: (() => void) | null = null;
  open() {}
  setRequestHeader() {}
  getAllResponseHeaders = () => '';
  addEventListener() {}
  abort() {}
  send() {
    this.status = 401;
    this.readyState = 4;
    queueMicrotask(() => this.onloadend?.());
  }
}

beforeEach(() => {
  sessionStorage.clear();
  replaceLocation.mockClear();
});

it('goes to the identity host after a 401 and comes back to the same address', async () => {
  vi.stubGlobal(
    'fetch',
    vi.fn(() => Promise.resolve(Response.json({ authority: 'https://id.example', clientId: 'booking' }))),
  );
  await loadConfig();
  vi.stubGlobal('XMLHttpRequest', Unauthorized);
  at(address);

  await createQueries()
    .fetchQuery({ queryKey: ['rooms'], queryFn: () => http.get('/room-management/rooms') })
    .catch(() => undefined);
  await vi.waitFor(() => expect(replaceLocation).toHaveBeenCalled());

  const signIn = new URL(replaceLocation.mock.calls[0]![0]);
  expect(signIn.origin + signIn.pathname).toBe('https://id.example/connect/authorize');
  expect(signIn.searchParams.get('redirect_uri')).toBe(new URL('callback', document.baseURI).href);

  vi.stubGlobal(
    'fetch',
    vi.fn(() => Promise.resolve(Response.json({ access_token: 'access', id_token: 'id' }))),
  );
  const replace = vi.spyOn(history, 'replaceState').mockImplementation(() => undefined);
  at(`${new URL('callback', document.baseURI).href}?code=1&state=${signIn.searchParams.get('state')}`);
  await ensureSession();

  expect(replace).toHaveBeenCalledWith(null, '', address);
});
