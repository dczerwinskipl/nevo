import { Field, TextInput } from '@nevo/ui';
import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { Choice } from '../../shared/Choice';
import { FormDialog } from '../../shared/FormDialog';
import { freeId } from '../roles/CreateRoleDialog';
import type { NewSecret } from './SecretDialog';
import { Addresses, areAddresses, lines } from './addresses';
import { registerClient } from './api';
import { type ClientKind, useClients } from './data';

export function AddApplicationDialog({
  onClose,
  onCreated,
}: {
  onClose: () => void;
  onCreated: (created: NewSecret) => void;
}) {
  const { t } = useTranslation();
  const [name, setName] = useState('');
  const [typedId, setTypedId] = useState<string>();
  const [kind, setKind] = useState<ClientKind>('web');
  const [signedIn, setSignedIn] = useState('');
  const [signedOut, setSignedOut] = useState('');
  const created = useRef<NewSecret>(undefined);
  const clients = useClients();
  const clientId =
    typedId ??
    freeId(
      name,
      clients.data?.map((client) => client.clientId),
    );
  const service = kind === 'service';
  const [redirects, afterSignOut] = service ? [[], []] : [lines(signedIn), lines(signedOut)];

  return (
    <FormDialog
      ready={
        name.trim() !== '' &&
        clientId !== '' &&
        areAddresses([...redirects, ...afterSignOut]) &&
        (service || redirects.length > 0)
      }
      submit={async () => {
        const answer = await registerClient({
          clientId,
          displayName: name.trim(),
          confidential: kind !== 'browser',
          grantTypes: [service ? 'client_credentials' : 'authorization_code'],
          redirectUris: redirects,
          postLogoutRedirectUris: afterSignOut,
        });
        created.current = { clientId: answer.clientId, secret: answer.clientSecret };
      }}
      submitLabel={t('addApplication.submit')}
      title={t('addApplication.title')}
      onClose={onClose}
      onDone={() => onCreated(created.current!)}
    >
      <Field>
        <Field.Label>{t('name')}</Field.Label>
        <TextInput
          autoComplete="off"
          autoFocus
          value={name}
          onChange={(event) => setName(event.target.value)}
        />
      </Field>
      <Field>
        <Field.Label>{t('client.id')}</Field.Label>
        <TextInput
          autoCapitalize="none"
          autoComplete="off"
          spellCheck={false}
          value={clientId}
          onChange={(event) => setTypedId(event.target.value)}
        />
      </Field>
      <Choice
        label={t('type')}
        options={(['web', 'browser', 'service'] as const).map((key) => [key, t(`client.${key}`)] as const)}
        value={kind}
        onChange={(value) => setKind(value as ClientKind)}
      />
      {service ? null : (
        <>
          <Addresses
            label={t('addresses.signedIn')}
            placeholder="https://"
            value={signedIn}
            onChange={setSignedIn}
          />
          <Addresses label={t('addresses.signedOut')} value={signedOut} onChange={setSignedOut} />
        </>
      )}
    </FormDialog>
  );
}
