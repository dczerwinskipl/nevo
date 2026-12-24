import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { Choice } from '../../../shared/form/Choice';
import { FormDialog } from '../../../shared/form/FormDialog';
import { useNotify } from '../../../shared/notify';
import type { User } from '../../users/read-model';
import { assignRole } from '../api';
import { ScopeFields } from '../scope/ScopeFields';
import { useRoleDimensions } from '../scope/useRoleDimensions';
import { useScopeDraft } from '../scope/useScopeDraft';
import { useRoleOptions } from './useRoleOptions';
import { UserPicker } from './UserPicker';

/** From the user the role is chosen, from the role the user. */
export function AssignRoleDialog({
  onClose,
  ...given
}: { onClose: () => void } & ({ roleId: string; user?: never } | { roleId?: never; user: User })) {
  const { t } = useTranslation();
  const notify = useNotify();
  const roles = useRoleOptions();
  /** The other one: a role for the given user, a user for the given role. */
  const [chosen, setChosen] = useState('');
  const roleId = given.roleId ?? chosen;
  const userId = given.user?.id ?? chosen;
  const scope = useScopeDraft(useRoleDimensions(roleId));
  const role = roles.find(([id]) => id === roleId)?.[1] ?? '';

  return (
    <FormDialog
      description={
        given.user
          ? t('assignRole.description', { name: given.user.name })
          : t('assignRole.ofRole', { name: role })
      }
      ready={scope.ready && chosen !== ''}
      submit={() => assignRole(userId, roleId, scope.scope)}
      submitLabel={t('assignRole.submit')}
      title={t('assignRole.title')}
      onClose={onClose}
      onDone={() => notify(t('done.assignRole', { name: role }))}
    >
      {given.user ? (
        <Choice
          label={t('role_one')}
          options={roles}
          placeholder={t('assignRole.choose')}
          value={chosen}
          onChange={setChosen}
        />
      ) : (
        <UserPicker value={chosen} onChange={setChosen} />
      )}
      <ScopeFields draft={scope} />
    </FormDialog>
  );
}
