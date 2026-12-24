import { Field, TextInput } from '@nevo/ui';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { FormDialog } from '../../shared/FormDialog';
import { useNotify } from '../../shared/notify';
import { createRole } from './api';
import { useRoles } from './data';

/** "Obsługa klienta" is `obsluga-klienta`. */
const slug = (text: string) =>
  text
    .toLowerCase()
    .replace(/ł/g, 'l')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '');

/** A new role is empty, a copy starts with the permissions of the first one. */
export function CreateRoleDialog({
  from,
  onClose,
  onDone,
}: {
  from?: { name: string; permissions: string[] };
  onClose: () => void;
  onDone: (roleId: string) => void;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const roles = useRoles();
  const [name, setName] = useState(from ? t('createRole.copyOf', { name: from.name }) : '');
  const id = freeId(
    name,
    roles.data?.map(({ roleId }) => roleId),
  );

  return (
    <FormDialog
      description={t(from ? 'createRole.copyDescription' : 'createRole.description')}
      ready={id !== ''}
      submit={() => createRole(id, name.trim(), from?.permissions ?? [])}
      submitLabel={t('createRole.submit')}
      title={t(from ? 'createRole.copyTitle' : 'createRole.title')}
      onClose={onClose}
      onDone={() => {
        notify(t('done.createRole', { name: name.trim() }));
        onDone(id);
      }}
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
    </FormDialog>
  );
}

/** An id made of a name, with a number when another one has it. */
export function freeId(name: string, taken: string[] = []) {
  const base = slug(name);
  let id = base;
  for (let next = 2; taken.includes(id); next++) {
    id = `${base}-${next}`;
  }

  return id;
}
