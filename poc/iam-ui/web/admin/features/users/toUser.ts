import type { AuditEntry } from '../events/api';
import type { Account } from './api';
import type { User } from './data';

/** The API has no state of the password: the newest event about it tells. */
export function toUser(account: Account, events: AuditEntry[]): User {
  const last = (...actions: string[]) => events.find(({ action }) => actions.includes(action));
  const reset = 'account.password-reset-initiated';
  const set = ['password.reset', 'password.changed', 'poc.admin-password-set'];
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
