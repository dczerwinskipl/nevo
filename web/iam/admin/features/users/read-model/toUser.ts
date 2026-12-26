import type { AuditEntry } from '../../events/read-model';
import type { Account } from './api';

/** `reset`: an administrator reset the password and the user has not set a new one yet. */
export type Status = 'active' | 'locked' | 'invited' | 'reset' | 'inactive';

/** An account with what the event log knows about it: the account itself has no dates. */
export interface User {
  id: string;
  name: string;
  email: string;
  mfa: boolean;
  status: Status;
  /** Newest first. */
  events: AuditEntry[];
  lastSignIn?: string;
  /** Absent when there is no password now. */
  passwordSetAt?: string;
  /** The newest link to set a password. */
  linkSentAt?: string;
}

/** The API has no state of the password: the newest event about it tells. */
export function toUser(account: Account, events: AuditEntry[]): User {
  const last = (...actions: string[]) => events.find(({ action }) => actions.includes(action));
  const reset = 'account.password-reset-initiated';
  const set = ['password.reset', 'password.changed'];
  const lastSignIn = last('authentication.succeeded')?.recordedAt;
  const password = last(reset, ...set);
  const invited = last('account.created') && !last(...set) && !lastSignIn;

  return {
    id: account.accountId,
    name: account.userName ?? account.accountId,
    email: account.email ?? '',
    mfa: account.mfaEnabled,
    status: account.isDeactivated
      ? 'inactive'
      : account.isLockedOut
        ? 'locked'
        : invited
          ? 'invited'
          : password?.action === reset
            ? 'reset'
            : 'active',
    events,
    lastSignIn,
    passwordSetAt: password?.action === reset ? undefined : password?.recordedAt,
    linkSentAt: last('account.created', reset, 'password.reset-requested')?.recordedAt,
  };
}
