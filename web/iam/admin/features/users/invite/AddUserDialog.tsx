import { Field, InlineNote, TextInput } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { Choice } from '../../../shared/form/Choice';
import { FormDialog } from '../../../shared/form/FormDialog';
import { useNotify } from '../../../shared/notify';
import { may } from '../../../shared/rights';
import { ScopeFields } from '../../access';
import { useRoleOptions } from '../../roles';
import { NO_ROLE, useInvitation } from './useInvitation';

/** The browser takes `anna@firma`, and IAM takes even less. */
const EMAIL = '[^\\s@,;]+@[^\\s@,;]+\\.[^\\s@,;]+';

/** A new person is ready to work after one step: who they are and what they may do. */
export function AddUserDialog({ onClose, onDone }: { onClose: () => void; onDone: (id: string) => void }) {
  const { t } = useTranslation();
  const notify = useNotify();
  const roles = useRoleOptions();
  const { change, created, draft, id, sameEmail, scope, send } = useInvitation();

  return (
    <FormDialog
      description={t('addUser.description')}
      errorTitle={created ? t('addUser.roleFailed') : undefined}
      ready={scope.ready}
      submit={send}
      submitLabel={t('addUser.submit')}
      title={t('addUser.title')}
      onClose={onClose}
      onDone={(email) => {
        notify(t('done.invite', { email }));
        onDone(id);
      }}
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
          value={draft.userName}
          onChange={(event) => change({ userName: event.target.value })}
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
          value={draft.email}
          onChange={(event) => change({ email: event.target.value })}
        />
        {sameEmail ? (
          <InlineNote tone="attention">{t('addUser.sameEmail', { name: sameEmail.name })}</InlineNote>
        ) : null}
      </Field>
      {may('roles', 'permissions', 'manageAccess') ? (
        <Choice
          label={t('role_one')}
          options={[[NO_ROLE, t('addUser.noRole')], ...roles]}
          value={draft.roleId}
          onChange={(roleId) => change({ roleId })}
        />
      ) : (
        <InlineNote>{t('addUser.roleHidden')}</InlineNote>
      )}
      <ScopeFields draft={scope} />
    </FormDialog>
  );
}
