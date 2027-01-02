// @vitest-environment jsdom
import { expect, it, vi } from 'vitest';

import { loadConfig } from './config';
import { ensureSession, signIn } from './session';

// The path of the management API is not where one signs in: OAuth stays at the root of the identity host.
it('signs in at the identity host, wherever the management API is', async () => {
  const fetched = vi.fn((input: string | URL) =>
    Promise.resolve(
      Response.json(
        String(input).endsWith('config.json')
          ? { authority: 'https://iam.example', clientId: 'console', apiBasePath: '/api/iam' }
          : { access_token: 'access', id_token: 'id' },
      ),
    ),
  );
  vi.stubGlobal('fetch', fetched);
  const assign = vi.fn<(url: string) => void>();
  vi.stubGlobal('location', { href: document.baseURI, assign });
  await loadConfig();

  void signIn(document.baseURI);
  await vi.waitFor(() => expect(assign).toHaveBeenCalledOnce());
  const authorize = new URL(assign.mock.calls[0][0]);
  expect(authorize.origin + authorize.pathname).toBe('https://iam.example/connect/authorize');

  const query = `?code=code&state=${authorize.searchParams.get('state')}`;
  vi.stubGlobal('location', { href: new URL(`callback${query}`, document.baseURI).href, search: query, assign });
  await ensureSession();
  expect(String(fetched.mock.lastCall![0])).toBe('https://iam.example/connect/token');
});
