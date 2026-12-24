import { Field, TextInput } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useFormat } from '../../../shared/format';
import { FormDialog } from '../../../shared/form/FormDialog';
import { freeId } from '../../../shared/freeId';
import { useNotify } from '../../../shared/notify';
import { createRole } from '../api';
import { type Role, useRoles } from '../read-model';

/** A new role is empty, a copy starts with the permissions of the first one. The new one opens. */
export function CreateRoleDialog({ from, onClose }: { from?: Role; onClose: () => void }) {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const notify = useNotify();
  const roles = useRoles();
  const [name, setName] = useState(from ? t('createRole.copyOf', { name: format.role(from) }) : '');
  const id = freeId(
    name,
    roles.data?.map(({ roleId }) => roleId),
  );

  return (
    <FormDialog
      description={t(from ? 'createRole.copyDescription' : 'createRole.description')}
      ready={id !== ''}
      submit={async () => {
        const role = { roleId: id, name: name.trim() };
        await createRole(role.roleId, role.name, from?.permissions ?? []);

        return role;
      }}
      submitLabel={t('createRole.submit')}
      title={t(from ? 'createRole.copyTitle' : 'createRole.title')}
      onClose={onClose}
      onDone={(role) => {
        notify(t('done.createRole', { name: role.name }));
        void navigate({ to: '/roles/$roleId', params: { roleId: role.roleId } });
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
