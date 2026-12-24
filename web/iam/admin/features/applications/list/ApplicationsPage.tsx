import { useNavigate } from '@tanstack/react-router';
import { AppWindow } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { applicationOfClient } from '../../../made-up';
import { LoadingRows } from '../../../shared/page/LoadingRows';
import { Page } from '../../../shared/page/Page';
import { AddApplicationDialog } from '../add/AddApplicationDialog';
import { useClients } from '../read-model';
import { SecretDialog } from '../secret/SecretDialog';
import { ApplicationList } from './ApplicationList';

export function ApplicationsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const clients = useClients();
  const [dialog, setDialog] = useState<'add' | { clientId: string; secret: string }>();
  const open = (clientId: string) => void navigate({ to: '/applications/$clientId', params: { clientId } });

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
                onPress: () => setDialog('add'),
              },
            ],
        icon: AppWindow,
        title: t('applications'),
      }}
      onRetry={clients.refetch}
    >
      {clients.data ? (
        <ApplicationList
          clients={clients.data.toSorted((a, b) =>
            applicationOfClient(a).localeCompare(applicationOfClient(b)),
          )}
        />
      ) : (
        <LoadingRows rows={4} />
      )}
      {dialog === 'add' ? (
        <AddApplicationDialog
          onClose={() => setDialog(undefined)}
          onCreated={({ clientId, clientSecret }) =>
            clientSecret ? setDialog({ clientId, secret: clientSecret }) : open(clientId)
          }
        />
      ) : null}
      {typeof dialog === 'object' ? (
        <SecretDialog secret={dialog.secret} onClose={() => open(dialog.clientId)} />
      ) : null}
    </Page>
  );
}
