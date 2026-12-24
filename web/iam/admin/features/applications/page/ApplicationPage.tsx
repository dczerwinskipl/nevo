import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { AppWindow } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { applicationOfClient } from '../../../made-up';
import { DetailPage } from '../../../shared/page/DetailPage';
import { RedirectsDialog } from '../addresses/RedirectsDialog';
import { isConsole } from '../client';
import { DeleteApplicationDialog } from '../delete/DeleteApplicationDialog';
import { useClients } from '../read-model';
import { RotateSecretDialog } from '../secret/RotateSecretDialog';
import { SecretDialog } from '../secret/SecretDialog';
import { ApplicationSettings } from './ApplicationSettings';

const route = getRouteApi('/applications/$clientId');

export function ApplicationPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { clientId } = route.useParams();
  const clients = useClients();
  const client = clients.data?.find((item) => item.clientId === clientId);
  const [dialog, setDialog] = useState<'delete' | 'rotate' | 'redirects' | { secret: string }>();
  const close = () => setDialog(undefined);

  return (
    <DetailPage
      actions={
        client && !isConsole(client)
          ? [
              {
                id: 'delete',
                label: t('deleteApplication.submit'),
                tone: 'danger',
                onPress: () => setDialog('delete'),
              },
            ]
          : undefined
      }
      content={client && <ApplicationSettings client={client} onAsk={setDialog} />}
      error={clients.error}
      missing={{ icon: AppWindow, title: t('noApplication') }}
      name={client && applicationOfClient(client)}
      parent={{ name: t('applications'), onOpen: () => void navigate({ to: '/applications' }) }}
      pending={clients.isPending}
      title={t('application')}
      onRetry={clients.refetch}
    >
      {client && dialog === 'redirects' ? <RedirectsDialog client={client} onClose={close} /> : null}
      {client && dialog === 'rotate' ? (
        <RotateSecretDialog client={client} onClose={close} onRotated={(secret) => setDialog({ secret })} />
      ) : null}
      {client && dialog === 'delete' ? <DeleteApplicationDialog client={client} onClose={close} /> : null}
      {typeof dialog === 'object' ? <SecretDialog secret={dialog.secret} onClose={close} /> : null}
    </DetailPage>
  );
}
