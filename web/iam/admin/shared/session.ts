/**
 * Authorization code with PKCE against the identity host. The access token stays in memory; a
 * reload signs in again silently, because the identity host still has its own session.
 */
interface Config {
  /** Absent when the panel is served by the identity host itself. */
  readonly authority?: string;
  readonly clientId: string;
}

const PENDING = 'nevo-iam-admin.pending';

/** Marks a sign-in started because the answer to the previous one was not expected, so it is not repeated forever. */
const SECOND_TRY = 'again.';

const at = (path: string) => new URL(path, document.baseURI).href;

const config = (await (await fetch(at('config.json'))).json()) as Config;

export const authority = (config.authority ?? location.origin).replace(/\/$/, '');

let accessToken: string | undefined;

let idToken: string | undefined;

export const currentToken = () => accessToken;

/** IAM puts the name into the access token only; see "Before the console is a package" in the README. */
export function currentUserName(): string {
  const payload = accessToken?.split('.')[1]?.replace(/-/g, '+').replace(/_/g, '/') ?? '';
  const bytes = Uint8Array.from(atob(payload), (character) => character.charCodeAt(0));

  return (JSON.parse(new TextDecoder().decode(bytes)) as { name?: string }).name ?? '';
}

const base64Url = (bytes: Uint8Array) =>
  btoa(String.fromCharCode(...bytes))
    .replace(/\+/g, '-')
    .replace(/\//g, '_')
    .replace(/=+$/, '');

const random = () => base64Url(crypto.getRandomValues(new Uint8Array(32)));

/** Leaves the page for a sign-in, at once or by way of another page of IAM; the returned promise never resolves. */
async function leave(returnTo: string, prefix: string, way: (authorize: string) => string): Promise<never> {
  const verifier = random();
  const state = prefix + random();
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));
  const query = new URLSearchParams({
    response_type: 'code',
    client_id: config.clientId,
    redirect_uri: at('callback'),
    scope: 'openid',
    state,
    code_challenge: base64Url(new Uint8Array(digest)),
    code_challenge_method: 'S256',
  });
  // Together with leaving, so of several calls the last one is both remembered and followed.
  sessionStorage.setItem(PENDING, JSON.stringify({ verifier, state, returnTo }));
  location.assign(way(`${authority}/connect/authorize?${query}`));

  return new Promise(() => undefined);
}

export const signIn = (returnTo = location.href, prefix = '') =>
  leave(returnTo, prefix, (authorize) => authorize);

/** MFA is set up on the pages of IAM. The sign-in goes on from there, so the user comes back to this page. */
export const setUpMfa = () =>
  leave(location.href, '', (authorize) => {
    const { pathname, search } = new URL(authorize);

    return `${authority}/Account/Mfa?${new URLSearchParams({ ReturnUrl: pathname + search })}`;
  });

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
    // The sign-in page was open for long or in another tab. Its answer is not used, but IAM knows the user by now.
    return signIn(pending?.returnTo ?? document.baseURI, SECOND_TRY);
  }
  if (!pending || query.get('state') !== pending.state || !query.get('code')) {
    throw new Error(query.get('error_description') ?? 'The sign-in response is not valid.');
  }

  const response = await fetch(`${authority}/connect/token`, {
    method: 'POST',
    body: new URLSearchParams({
      grant_type: 'authorization_code',
      client_id: config.clientId,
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
  history.replaceState(null, '', pending.returnTo);
}

/** Where the identity host returns to after a sign-out; the console then opens its sign-in page. */
export const isSignedOut = () => location.href.split('?')[0] === at('signed-out');

/** The ID token proves who asks, so the identity host signs out without another question. */
export function signOut(): void {
  const query = new URLSearchParams({
    client_id: config.clientId,
    id_token_hint: idToken ?? '',
    post_logout_redirect_uri: at('signed-out'),
  });
  location.assign(`${authority}/connect/logout?${query}`);
}
