import { Button, EmptyState } from '@nevo/ui';
import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { AppWindow } from 'lucide-react';
import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { applicationOfClient } from '../../made-up';
import { FormDialog } from '../../shared/FormDialog';
import { LoadingRows, Page, useTrail } from '../../shared/Page';
import { useNotify } from '../../shared/notify';
import { useBack } from '../../shared/useBack';
import { ApplicationSettings, isConsole } from './ApplicationSettings';
import { RedirectsDialog } from './RedirectsDialog';
import { SecretDialog } from './SecretDialog';
import { deleteClient, rotateSecret } from './api';
import { useClients } from './data';

const route = getRouteApi('/applications/$clientId');

export function ApplicationPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const { clientId } = route.useParams();
  const clients = useClients();
  const client = clients.data?.find((item) => item.clientId === clientId);
  const [dialog, setDialog] = useState<'delete' | 'rotate' | 'redirects'>();
  const [secret, setSecret] = useState<string>();
  const rotated = useRef<string>(undefined);
  const name = client && applicationOfClient(client);
  const toList = () => void navigate({ to: '/applications' });
  const back = useBack(t('applications'), toList);
  const trail = useTrail(t('applications'), toList, name);
  const close = () => setDialog(undefined);

  return (
    <Page
      back={back}
      contentClassName="py-6"
      error={clients.error}
      header={{
        actions:
          client && !isConsole(client)
            ? [
                {
                  id: 'delete',
                  label: t('deleteApplication.submit'),
                  tone: 'danger',
                  onPress: () => setDialog('delete'),
                },
              ]
            : undefined,
        as: 'span',
        identityContent: trail,
        title: t('application'),
      }}
      onRetry={clients.refetch}
    >
      {client ? (
        <ApplicationSettings client={client} onAsk={setDialog} />
      ) : clients.isPending ? (
        <LoadingRows />
      ) : (
        <EmptyState
          actions={
            <Button variant="secondary" onClick={back.onBack}>
              {back.label}
            </Button>
          }
          icon={AppWindow}
          title={t('noApplication')}
          variant="pane"
        />
      )}
      {client && dialog === 'redirects' ? <RedirectsDialog client={client} onClose={close} /> : null}
      {client && dialog === 'rotate' ? (
        <FormDialog
          description={t('newSecret.question', { name })}
          submit={async () => {
            rotated.current = (await rotateSecret(clientId)).clientSecret ?? undefined;
          }}
          submitLabel={t('newSecret.submit')}
          title={t('newSecret.title')}
          onClose={close}
          onDone={() => setSecret(rotated.current)}
        />
      ) : null}
      {client && dialog === 'delete' ? (
        <FormDialog
          danger
          description={t('deleteApplication.description', { name })}
          submit={() => deleteClient(clientId)}
          submitLabel={t('deleteApplication.submit')}
          title={t('deleteApplication.title')}
          onClose={close}
          onDone={() => {
            notify(t('done.deleteApplication', { name }));
            void navigate({ to: '/applications', replace: true });
          }}
        />
      ) : null}
      {secret ? <SecretDialog secret={secret} onClose={() => setSecret(undefined)} /> : null}
    </Page>
  );
}
