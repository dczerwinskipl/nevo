import { useTranslation } from 'react-i18next';

import { applicationOfClient } from '../../made-up';
import { shortId } from '../../shared/ShortId';
import { useFormat } from '../../shared/format';
import { useClients } from '../applications/read-model';
import { useCatalog } from '../roles/read-model';
import { useAccounts } from '../users/read-model';

export type Names = ReturnType<typeof useNames>;

/** The log names everything by id. */
export function useNames() {
  const { t } = useTranslation();
  const format = useFormat();
  const accounts = useAccounts();
  const clients = useClients();
  const catalog = useCatalog();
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
    role: (id: string) => format.role(catalog.role(id) ?? id),
    permission: (id: string) => format.permission(catalog.permission(id) ?? id),
  };
}
