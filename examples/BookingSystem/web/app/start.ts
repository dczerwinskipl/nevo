import { loadConfig } from '../shared/config';
import { ensureSession, isSignedOut, signIn } from '../shared/session';

/** Everything that has to happen before the first page. */
export async function start(): Promise<void> {
  await loadConfig();
  if (isSignedOut()) {
    await signIn(document.baseURI);
  }
  await ensureSession();
}
