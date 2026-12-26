import { loadConfig } from '../shared/config';
import { loadProfile } from '../shared/profile';
import { ensureSession, isSignedOut, signIn } from '../shared/session';

/**
 * Everything the console needs before its first page. Modules do nothing when they are imported, so
 * whatever fails here ends in one place, and a test can import any of them.
 */
export async function start(): Promise<void> {
  await loadConfig();
  if (isSignedOut()) {
    await signIn(document.baseURI);
  }
  await ensureSession();
  await loadProfile();
}
