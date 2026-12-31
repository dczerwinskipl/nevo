// @vitest-environment jsdom
import { beforeEach, expect, it, vi } from 'vitest';

import { currentConfig } from '../shared/config';
import { ensureSession, signIn } from '../shared/session';
import { start } from './start';

vi.mock('../shared/session', () => ({
  ensureSession: vi.fn(() => Promise.resolve()),
  isSignedOut: () => location.pathname === '/signed-out',
  signIn: vi.fn(() => new Promise(() => undefined)),
}));
vi.mock('../shared/profile', () => ({ loadProfile: vi.fn(() => Promise.resolve()) }));

const answer = (response: Response) =>
  vi.stubGlobal(
    'fetch',
    vi.fn(() => Promise.resolve(response)),
  );

beforeEach(() => {
  vi.clearAllMocks();
  history.replaceState(null, '', '/');
});

// First, while nothing is loaded yet.
it('needs its configuration, and says so', async () => {
  expect(() => currentConfig()).toThrow('The configuration is not loaded.');

  answer(new Response(null, { status: 503 }));
  await expect(start()).rejects.toThrow('The configuration of the console is not available (503).');

  answer(new Response('<!doctype html>'));
  await expect(start()).rejects.toThrow();
  expect(ensureSession).not.toHaveBeenCalled();
});

it('takes the address of IAM from the configuration', async () => {
  answer(Response.json({ authority: 'https://iam.example/', clientId: 'console' }));
  await start();

  expect(currentConfig()).toEqual({
    authority: 'https://iam.example',
    clientId: 'console',
    apiAddress: 'https://iam.example/iam',
  });
  expect(ensureSession).toHaveBeenCalledOnce();
});

it('takes its own address when IAM serves the console', async () => {
  answer(Response.json({ authority: null, clientId: 'console' }));
  await start();

  expect(currentConfig().authority).toBe(location.origin);
});

it('opens the sign-in page after a sign-out', async () => {
  history.replaceState(null, '', '/signed-out');
  answer(Response.json({ authority: null, clientId: 'console' }));
  void start();

  await vi.waitFor(() => expect(signIn).toHaveBeenCalledWith(document.baseURI));
  expect(ensureSession).not.toHaveBeenCalled();
});
