import { correctClock } from './api/operation';
import { currentConfig } from './config';

/**
 * Authorization code with PKCE against the identity host. The access token stays in memory; a
 * reload signs in again silently, because the identity host still has its own session.
 */
const PENDING = 'nevo-booking.pending';

/** Marks a sign-in started because the answer to the previous one was not expected, so it is not repeated forever. */
const SECOND_TRY = 'again.';

const at = (path: string) => new URL(path, document.baseURI).href;

let accessToken: string | undefined;

let idToken: string | undefined;

export const currentToken = () => accessToken;

function claims(): { name?: string; sub?: string } {
  const payload = accessToken?.split('.')[1]?.replace(/-/g, '+').replace(/_/g, '/') ?? '';
  const bytes = Uint8Array.from(atob(payload), (character) => character.charCodeAt(0));

  return payload ? (JSON.parse(new TextDecoder().decode(bytes)) as { name?: string; sub?: string }) : {};
}

/** The identity host puts the name into the access token. */
export const currentUserName = (): string => claims().name ?? '';

/** Who is signed in, and in which application: what the tab keeps belongs to exactly this. */
export function currentOwner(): string | undefined {
  const { sub } = claims();
  const { authority, clientId } = currentConfig();

  return sub ? JSON.stringify([document.baseURI, authority, clientId, sub]) : undefined;
}

const base64Url = (bytes: Uint8Array) =>
  btoa(String.fromCharCode(...bytes))
    .replace(/\+/g, '-')
    .replace(/\//g, '_')
    .replace(/=+$/, '');

const random = () => base64Url(crypto.getRandomValues(new Uint8Array(32)));

/** Leaves the page for a sign-in and comes back to `returnTo`; the returned promise never resolves. */
export async function signIn(returnTo = location.href, prefix = ''): Promise<never> {
  const { authority, clientId } = currentConfig();
  const verifier = random();
  const state = prefix + random();
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));
  const query = new URLSearchParams({
    response_type: 'code',
    client_id: clientId,
    redirect_uri: at('callback'),
    scope: 'openid',
    state,
    code_challenge: base64Url(new Uint8Array(digest)),
    code_challenge_method: 'S256',
  });
  // Together with leaving, so of several calls the last one is both remembered and followed.
  // Replace the entry so a silent re-sign-in after a reload or 401 does not duplicate the current page in browser history.
  sessionStorage.setItem(PENDING, JSON.stringify({ verifier, state, returnTo }));
  location.replace(`${authority}/connect/authorize?${query}`);

  return new Promise(() => undefined);
}

/** Returns once there is a token, going through the identity host when there is none. */
export async function ensureSession(): Promise<void> {
  if (location.href.split('?')[0] !== at('callback')) {
    return signIn();
  }

  const query = new URLSearchParams(location.search);
  const stored = sessionStorage.getItem(PENDING);
  sessionStorage.removeItem(PENDING);
  const pending = stored
    ? (JSON.parse(stored) as { verifier: string; state: string; returnTo: string })
    : undefined;
  if (query.get('state') !== pending?.state && !query.get('state')?.startsWith(SECOND_TRY)) {
    // The sign-in page was open for long or in another tab. Its answer is not used, but the host knows the user by now.
    return signIn(pending?.returnTo ?? document.baseURI, SECOND_TRY);
  }
  if (!pending || query.get('state') !== pending.state || !query.get('code')) {
    throw new Error(query.get('error_description') ?? 'The sign-in response is not valid.');
  }

  const { authority, clientId } = currentConfig();
  const response = await fetch(`${authority}/connect/token`, {
    method: 'POST',
    body: new URLSearchParams({
      grant_type: 'authorization_code',
      client_id: clientId,
      redirect_uri: at('callback'),
      code: query.get('code')!,
      code_verifier: pending.verifier,
    }),
  });
  if (!response.ok) {
    throw new Error(`The identity host refused the code (${response.status}).`);
  }

  const tokens = (await response.json()) as { access_token: string; id_token: string };
  accessToken = tokens.access_token;
  idToken = tokens.id_token;
  correctClock(tokens.access_token);
  history.replaceState(null, '', pending.returnTo);
}

/** Where the identity host returns to after a sign-out; the application then opens the sign-in page. */
export const isSignedOut = () => location.href.split('?')[0] === at('signed-out');

/** The ID token proves who asks, so the identity host signs out without another question. */
export function signOut(): void {
  const { authority, clientId } = currentConfig();
  const query = new URLSearchParams({
    client_id: clientId,
    id_token_hint: idToken ?? '',
    post_logout_redirect_uri: at('signed-out'),
  });
  location.assign(`${authority}/connect/logout?${query}`);
}
