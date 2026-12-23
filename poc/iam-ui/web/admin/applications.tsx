import { MenuItem } from '@nevo/ui';
import { Link, useNavigate } from '@tanstack/react-router';
import { AppWindow, Server } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import type { Client } from './api';
import { kindOf, useClients } from './data';
import { AddApplicationDialog, SecretDialog, type NewSecret } from './forms';
import { useFormat } from './format';
import { List, Row, rowLink } from './list';
import { applicationOfClient, lastUsed } from './made-up';
import { useCopy } from './notify';
import { AppTile, LoadingRows, Page } from './parts';

const columns =
  '@min-[48rem]/page:grid-cols-[minmax(0,1fr)_12rem_9rem] @min-[48rem]/page:items-center';

export const ClientTile = ({ client, size }: { client: Client; size?: 'sm' | 'lg' }) => (
  <AppTile
    icon={kindOf(client) === 'service' ? Server : AppWindow}
    name={applicationOfClient(client)}
    size={size}
  />
);

/** Where people find it. This console has several addresses, one of them is open now. */
const hostOf = ({ clientId, redirectUris }: Client) => {
  const uri = clientId === 'iam-admin' ? location.href : redirectUris[0];

  return uri && URL.canParse(uri) ? new URL(uri).host : uri;
};

export function ApplicationsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const copy = useCopy();
  const clients = useClients();
  const [adding, setAdding] = useState(false);
  const [created, setCreated] = useState<NewSecret>();
  const open = (clientId: string) =>
    void navigate({ to: '/applications/$clientId', params: { clientId } });
  const sorted = clients.data?.toSorted((a, b) =>
    applicationOfClient(a).localeCompare(applicationOfClient(b)),
  );

  return (
    <Page
      error={clients.error}
      header={{
        actions: clients.error
          ? undefined
          : [
              {
                id: 'add',
                label: t('addApplication.title'),
                icon: 'plus',
                primary: true,
                onPress: () => setAdding(true),
              },
            ],
        icon: AppWindow,
        title: t('applications'),
      }}
      onRetry={clients.refetch}
    >
      {sorted ? (
        <List columns={columns} heads={[t('application'), t('type'), t('lastUsed')]}>
          {sorted.map((client) => {
            const name = applicationOfClient(client);
            const used = lastUsed(client);

            return (
              <Row
                cells={[t(`client.${kindOf(client)}`), used ? format.ago(used) : t('time.never')]}
                columns={columns}
                key={client.clientId}
                lead={<ClientTile client={client} />}
                link={
                  <Link
                    className={rowLink}
                    params={{ clientId: client.clientId }}
                    to="/applications/$clientId"
                  >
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
      ) : (
        <LoadingRows rows={4} />
      )}
      {adding ? (
        <AddApplicationDialog
          onClose={() => setAdding(false)}
          onCreated={(next) => (next.secret ? setCreated(next) : open(next.clientId))}
        />
      ) : null}
      {created?.secret ? (
        <SecretDialog secret={created.secret} onClose={() => open(created.clientId)} />
      ) : null}
    </Page>
  );
}
