import { chooseMadeUpState } from '../made-up';
import { loadConfig } from '../shared/config';
import { ensureSession, isSignedOut, signIn } from '../shared/session';

/** Everything that has to happen before the first page. */
export async function start(): Promise<void> {
  // Before signing in, which leaves the page: the choice is kept in the browser.
  if (chooseMadeUpState(location.search)) {
    // Once only: a reload of a page that was reset would delete what was changed since.
    const address = new URL(location.href);
    address.searchParams.delete('state');
    history.replaceState(null, '', address);
  }
  await loadConfig();
  if (isSignedOut()) {
    await signIn(document.baseURI);
  }
  await ensureSession();
}
