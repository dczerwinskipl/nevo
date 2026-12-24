import { useTranslation } from 'react-i18next';

import { applicationOfClient, signedInTo } from '../../made-up';
import { shortId } from '../../shared/ShortId';
import { named, useFormat } from '../../shared/format';
import { useClients } from '../applications/data';
import { usePermissions, useRoles } from '../roles/data';
import { useAccounts } from '../users/data';
import type { AuditEntry } from './api';

/** The log names everything by id. */
export function useNames() {
  const { t } = useTranslation();
  const format = useFormat();
  const accounts = useAccounts();
  const clients = useClients();
  const permissions = usePermissions();
  const roles = useRoles();
  const userName = (id: string) => accounts.data?.find(({ accountId }) => accountId === id)?.userName;
  const unnamed = t(accounts.data ? 'deletedUser' : 'user');

  return {
    clients: clients.data ?? [],
    pending: accounts.isPending,
    userName,
    /** A deleted account leaves only its id. Without the right to see the accounts there is no name either. */
    unnamed,
    user: (id: string) => userName(id) ?? `${unnamed} ${shortId(id)}`,
    client: (id: string) => {
      const client = clients.data?.find(({ clientId }) => clientId === id);

      return client ? applicationOfClient(client) : id;
    },
    role: (id: string) => {
      const role = roles.data?.find(({ roleId }) => roleId === id);

      return role ? format.role(role) : id;
    },
    permission: (id: string) => {
      const permission = permissions.data?.find((item) => item.permission === id);

      return permission ? format.permission(permission) : id;
    },
  };
}

/** What is worth knowing about an event besides its name. */
export function useAbout() {
  const { t } = useTranslation();
  const names = useNames();

  return (entry: AuditEntry): string[] => {
    const { actor, details, reasonCode, target } = entry;
    const application = signedInTo(entry, names.clients);

    return [
      application && applicationOfClient(application),
      details?.role && names.role(details.role),
      details?.permission && names.permission(details.permission),
      reasonCode && reasonCode !== 'mfa' && named(t, 'reasonCode', reasonCode, reasonCode),
      actor && target && `${actor.kind}:${actor.id}` !== target
        ? t('by', { name: actor.kind === 'user' ? names.user(actor.id) : t('system') })
        : undefined,
    ].filter((part): part is string => Boolean(part));
  };
}
