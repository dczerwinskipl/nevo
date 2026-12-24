import { http } from './api/http';
import type { Scope } from './api/scope';

/** The signed-in user. A permission given twice is there twice. */
export interface Profile {
  userName: string;
  email: string | null;
  mfaEnabled: boolean;
  permissions: { permission: string; displayName: string; group: string | null; scope: Scope }[];
}

let own: Profile | undefined;

/** Once, when the console starts: what a page shows and offers depends on it. */
export async function loadProfile(): Promise<void> {
  own = await http.get<Profile>('/me');
}

export function currentProfile(): Profile {
  if (!own) {
    throw new Error('The profile is not loaded.');
  }

  return own;
}
