import { chooseMadeUpState } from '../made-up';
import { loadConfig } from '../shared/config';
import { ensureSession, isSignedOut, signIn } from '../shared/session';

/** Everything that has to happen before the first page. */
export async function start(): Promise<void> {
  // Before signing in, which leaves the page: the choice is kept in the browser.
  chooseMadeUpState(location.search);
  await loadConfig();
  if (isSignedOut()) {
    await signIn(document.baseURI);
  }
  await ensureSession();
}
