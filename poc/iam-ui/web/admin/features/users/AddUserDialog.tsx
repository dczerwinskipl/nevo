import { Field, InlineNote, TextInput } from '@nevo/ui';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { Choice } from '../../shared/Choice';
import { FormDialog } from '../../shared/FormDialog';
import { useNotify } from '../../shared/notify';
import { may } from '../../shared/rights';
import { assignRole } from './access/api';
import { useRoleDimensions, useRoleOptions, useScope } from './access/scopeFields';
import { createAccount } from './api';
import { useUsers } from './data';

/** The browser takes `anna@firma`, and IAM takes even less. */
const EMAIL = '[^\\s@,;]+@[^\\s@,;]+\\.[^\\s@,;]+';

/** A new person is ready to work after one step: who they are and what they may do. */
export function AddUserDialog({ onClose, onDone }: { onClose: () => void; onDone: (id: string) => void }) {
  const { t } = useTranslation();
  const notify = useNotify();
  const queries = useQueryClient();
  const { users } = useUsers();
  const [email, setEmail] = useState('');
  const [roleId, setRoleId] = useState(NO_ROLE);
  const { fields, ready, scope } = useScope(useRoleDimensions(roleId));
  const options = useRoleOptions();
  const [id] = useState(() => crypto.randomUUID());
  // Two requests: when only the role was refused, a second try must not create the user again.
  const [created, setCreated] = useState(false);
  const sameEmail = users.find(
    (user) =>
      user.id !== id && email.trim() !== '' && user.email.toLowerCase() === email.trim().toLowerCase(),
  );

  return (
    <FormDialog
      description={t('addUser.description')}
      errorTitle={created ? t('addUser.roleFailed') : undefined}
      ready={ready}
      submit={async (form) => {
        const to = email.trim();
        if (!created) {
          await createAccount(id, String(form.get('userName')).trim(), to);
          setCreated(true);
          void queries.invalidateQueries({ queryKey: ['accounts'] });
        }
        if (roleId !== NO_ROLE) {
          await assignRole(id, roleId, scope);
        }
        notify(t('done.invite', { email: to }));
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
          readOnly={created}
          required
          spellCheck={false}
        />
      </Field>
      <Field>
        <Field.Label>{t('email')}</Field.Label>
        <TextInput
          autoComplete="off"
          name="email"
          pattern={EMAIL}
          readOnly={created}
          required
          title={t('addUser.emailExample')}
          type="email"
          value={email}
          onChange={(event) => setEmail(event.target.value)}
        />
        {sameEmail ? (
          <InlineNote tone="attention">{t('addUser.sameEmail', { name: sameEmail.name })}</InlineNote>
        ) : null}
      </Field>
      {may('roles', 'permissions', 'manageAccess') ? (
        <Choice
          label={t('role_one')}
          options={[[NO_ROLE, t('addUser.noRole')], ...options]}
          value={roleId}
          onChange={setRoleId}
        />
      ) : (
        <InlineNote>{t('addUser.roleHidden')}</InlineNote>
      )}
      {fields}
    </FormDialog>
  );
}

const NO_ROLE = '-';
