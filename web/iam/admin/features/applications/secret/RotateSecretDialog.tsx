import { useTranslation } from 'react-i18next';

import { applicationOfClient } from '../../../made-up';
import { FormDialog } from '../../../shared/form/FormDialog';
import { rotateSecret } from '../api';
import type { Client } from '../read-model';

/** The old secret stops working at once. */
export function RotateSecretDialog({
  client,
  onClose,
  onRotated,
}: {
  client: Client;
  onClose: () => void;
  onRotated: (secret: string) => void;
}) {
  const { t } = useTranslation();

  return (
    <FormDialog
      description={t('newSecret.question', { name: applicationOfClient(client) })}
      submit={() => rotateSecret(client.clientId)}
      submitLabel={t('newSecret.submit')}
      title={t('newSecret.title')}
      onClose={onClose}
      onDone={({ clientSecret }) => {
        if (clientSecret) {
          onRotated(clientSecret);
        }
      }}
    />
  );
}
