import { MenuItem } from '@nevo/ui';
import { Link } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { applicationOfClient, lastUsed } from '../../../made-up';
import { useFormat } from '../../../shared/format';
import { useCopy } from '../../../shared/notify';
import { List, Row, rowLink } from '../../../shared/page/list';
import { isConsole, kindOf } from '../client';
import { ClientTile } from '../ClientTile';
import type { Client } from '../read-model';

const columns = '@min-[48rem]/page:grid-cols-[minmax(0,1fr)_12rem_9rem] @min-[48rem]/page:items-center';

/** Where people find it. This console has several addresses, one of them is open now. */
function hostOf(client: Client) {
  const uri = isConsole(client) ? location.href : client.redirectUris[0];

  return uri && URL.canParse(uri) ? new URL(uri).host : uri;
}

export function ApplicationList({ clients }: { clients: Client[] }) {
  const { t } = useTranslation();
  const format = useFormat();
  const copy = useCopy();

  return (
    <List columns={columns} heads={[t('application'), t('type'), t('lastUsed')]}>
      {clients.map((client) => {
        const name = applicationOfClient(client);
        const used = lastUsed(client);

        return (
          <Row
            cells={[t(`client.${kindOf(client)}`), used ? format.ago(used) : t('time.never')]}
            columns={columns}
            key={client.clientId}
            lead={<ClientTile client={client} />}
            link={
              <Link className={rowLink} params={{ clientId: client.clientId }} to="/applications/$clientId">
                {name}
              </Link>
            }
            menu={
              <MenuItem onSelect={() => void copy(t('client.id'), client.clientId)}>
                {t('client.copyId')}
              </MenuItem>
            }
            sub={hostOf(client) ?? t('client.noUser')}
            title={name}
          />
        );
      })}
    </List>
  );
}
