import { Field, TextInput } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { Choice } from '../../../shared/form/Choice';
import { FormDialog } from '../../../shared/form/FormDialog';
import { AddressesField } from '../addresses/AddressesField';
import { registerClient, type Secret } from '../api';
import { type ClientKind, clientKinds } from '../client';
import { useApplicationDraft } from './useApplicationDraft';

export function AddApplicationDialog({
  onClose,
  onCreated,
}: {
  onClose: () => void;
  onCreated: (created: Secret) => void;
}) {
  const { t } = useTranslation();
  const { change, client, draft, ready } = useApplicationDraft();

  return (
    <FormDialog
      ready={ready}
      submit={() => registerClient(client)}
      submitLabel={t('addApplication.submit')}
      title={t('addApplication.title')}
      onClose={onClose}
      onDone={onCreated}
    >
      <Field>
        <Field.Label>{t('name')}</Field.Label>
        <TextInput
          autoComplete="off"
          autoFocus
          value={draft.name}
          onChange={(event) => change({ name: event.target.value })}
        />
      </Field>
      <Field>
        <Field.Label>{t('client.id')}</Field.Label>
        <TextInput
          autoCapitalize="none"
          autoComplete="off"
          spellCheck={false}
          value={client.clientId}
          onChange={(event) => change({ typedId: event.target.value })}
        />
      </Field>
      <Choice
        label={t('type')}
        options={clientKinds.map((kind) => [kind, t(`client.${kind}`)])}
        value={draft.kind}
        onChange={(kind) => change({ kind: kind as ClientKind })}
      />
      {draft.kind === 'service' ? null : (
        <>
          <AddressesField
            label={t('addresses.signedIn')}
            placeholder="https://"
            value={draft.signedIn}
            onChange={(signedIn) => change({ signedIn })}
          />
          <AddressesField
            label={t('addresses.signedOut')}
            value={draft.signedOut}
            onChange={(signedOut) => change({ signedOut })}
          />
        </>
      )}
    </FormDialog>
  );
}
