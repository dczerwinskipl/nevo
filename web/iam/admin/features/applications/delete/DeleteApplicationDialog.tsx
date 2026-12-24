import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { applicationOfClient } from '../../../made-up';
import { FormDialog } from '../../../shared/form/FormDialog';
import { useNotify } from '../../../shared/notify';
import { deleteClient } from '../api';
import type { Client } from '../read-model';

export function DeleteApplicationDialog({ client, onClose }: { client: Client; onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const name = applicationOfClient(client);

  return (
    <FormDialog
      danger
      description={t('deleteApplication.description', { name })}
      submit={() => deleteClient(client.clientId)}
      submitLabel={t('deleteApplication.submit')}
      title={t('deleteApplication.title')}
      onClose={onClose}
      onDone={() => {
        notify(t('done.deleteApplication', { name }));
        // Nobody goes back to an application that is gone.
        void navigate({ to: '/applications', replace: true });
      }}
    />
  );
}
