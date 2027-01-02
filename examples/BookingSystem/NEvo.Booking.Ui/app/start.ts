import { loadConfig } from '../shared/config';
import { currentOwner, ensureSession, isSignedOut, signIn } from '../shared/session';
import { startSteps } from '../shared/step/steps';

/** Everything that has to happen before the first page. */
export async function start(): Promise<void> {
  await loadConfig();
  if (isSignedOut()) {
    await signIn(document.baseURI);
  }
  await ensureSession();
  // Before the first page: what is left of another user, or too old, is removed.
  startSteps(currentOwner());
}
