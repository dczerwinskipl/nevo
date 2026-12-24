import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { FormDialog } from '../../../shared/form/FormDialog';
import { useNotify } from '../../../shared/notify';
import { areAddresses, linesOf } from '../addresses';
import { AddressesField } from '../AddressesField';
import { changeRedirects, type Client } from '../api';

/** The API changes the addresses after sign-in only. */
export function RedirectsDialog({ client, onClose }: { client: Client; onClose: () => void }) {
  const { t } = useTranslation();
  const notify = useNotify();
  const [text, setText] = useState(client.redirectUris.join('\n'));
  const addresses = linesOf(text);

  return (
    <FormDialog
      ready={addresses.length > 0 && areAddresses(addresses)}
      submit={() => changeRedirects(client.clientId, addresses)}
      submitLabel={t('save')}
      title={t('addresses.title')}
      onClose={onClose}
      onDone={() => notify(t('done.redirects'))}
    >
      <AddressesField label={t('addresses.signedIn')} value={text} onChange={setText} />
    </FormDialog>
  );
}
