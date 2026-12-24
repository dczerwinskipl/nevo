import { Field, TextInput } from '@nevo/ui';
import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { Choice } from '../../shared/Choice';
import { FormDialog } from '../../shared/FormDialog';
import { useNotify } from '../../shared/notify';
import { assignRole } from './access/api';
import { useRoleDimensions, useRoleOptions, useScope } from './access/scopeFields';
import { createAccount } from './api';

/** A new person is ready to work after one step: who they are and what they may do. */
export function AddUserDialog({ onClose, onDone }: { onClose: () => void; onDone: (id: string) => void }) {
  const { t } = useTranslation();
  const notify = useNotify();
  const [roleId, setRoleId] = useState(NO_ROLE);
  const { fields, ready, scope } = useScope(useRoleDimensions(roleId));
  const options = useRoleOptions();
  const [id] = useState(() => crypto.randomUUID());
  // Two requests: when only the role was refused, a second try must not create the user again.
  const created = useRef(false);

  return (
    <FormDialog
      description={t('addUser.description')}
      ready={ready}
      submit={async (form) => {
        const email = String(form.get('email'));
        if (!created.current) {
          await createAccount(id, String(form.get('userName')), email);
          created.current = true;
        }
        if (roleId !== NO_ROLE) {
          await assignRole(id, roleId, scope);
        }
        notify(t('done.invite', { email }));
      }}
      submitLabel={t('addUser.submit')}
      title={t('addUser.title')}
      onClose={onClose}
      onDone={() => onDone(id)}
    >
      <Field>
        <Field.Label>{t('userName')}</Field.Label>
        <TextInput
          autoCapitalize="none"
          autoComplete="off"
          name="userName"
          placeholder={t('addUser.example')}
          required
          spellCheck={false}
        />
      </Field>
      <Field>
        <Field.Label>{t('email')}</Field.Label>
        <TextInput autoComplete="off" name="email" required type="email" />
      </Field>
      <Choice
        label={t('role_one')}
        options={[[NO_ROLE, t('addUser.noRole')], ...options]}
        value={roleId}
        onChange={setRoleId}
      />
      {fields}
    </FormDialog>
  );
}

const NO_ROLE = '-';
