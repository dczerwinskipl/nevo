// @vitest-environment jsdom
import { beforeEach, expect, it, vi } from 'vitest';

vi.mock('../session', () => ({ currentToken: () => 'token' }));

/** The console as it starts: what `config.json` says, then the addresses of the requests it sends. */
async function requests(config: object) {
  vi.stubGlobal(
    'fetch',
    vi.fn(() => Promise.resolve(Response.json(config))),
  );
  // The HTTP client sends by XMLHttpRequest. Nothing answers here; the address it was opened with is what counts.
  const open = vi.spyOn(XMLHttpRequest.prototype, 'open');
  vi.spyOn(XMLHttpRequest.prototype, 'send').mockImplementation(function (this: XMLHttpRequest) {
    queueMicrotask(() => this.dispatchEvent(new ProgressEvent('error')));
  });
  const { loadConfig } = await import('../config');
  const { http } = await import('./http');
  await loadConfig();
  await http.get('/me').catch(() => undefined);
  await http.post('/roles', {}).catch(() => undefined);

  return open.mock.calls.map(([, url]) => String(url));
}

// The configuration and the client are made once, so every test has its own.
beforeEach(() => {
  vi.resetModules();
  vi.restoreAllMocks();
});

it('sends the management requests below /iam of the identity host', async () => {
  expect(await requests({ authority: 'https://iam.example/', clientId: 'console' })).toEqual([
    'https://iam.example/iam/me',
    'https://iam.example/iam/roles',
  ]);
});

it.each([
  ['/iam', '/iam'],
  ['/api/iam', '/api/iam'],
  ['/api/iam/', '/api/iam'],
  ['/api/iam//', '/api/iam'],
  ['/', ''],
])('sends them below the path the host names: %s', async (apiBasePath, path) => {
  expect(await requests({ authority: 'https://iam.example', clientId: 'console', apiBasePath })).toEqual([
    `https://iam.example${path}/me`,
    `https://iam.example${path}/roles`,
  ]);
});

it('sends them to its own host when IAM serves the console', async () => {
  expect(await requests({ authority: null, clientId: 'console' })).toEqual([
    `${location.origin}/iam/me`,
    `${location.origin}/iam/roles`,
  ]);
});
