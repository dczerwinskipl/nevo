import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { Choice } from '../../../shared/Choice';
import { FormDialog } from '../../../shared/FormDialog';
import { useNotify } from '../../../shared/notify';
import { type User, useUsers } from '../data';
import { assignRole } from './api';
import { useRoleDimensions, useRoleOptions, useScope } from './scopeFields';

/** From the user the role is chosen, from the role the user. */
export function AssignRoleDialog({
  onClose,
  roleId: givenRole,
  user: givenUser,
}: {
  onClose: () => void;
  roleId?: string;
  user?: User;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const roles = useRoleOptions();
  const { users } = useUsers();
  const [roleId, setRoleId] = useState(givenRole ?? '');
  const [userId, setUserId] = useState(givenUser?.id ?? '');
  const { fields, ready, scope } = useScope(useRoleDimensions(roleId));
  const role = roles.find(([id]) => id === roleId)?.[1] ?? '';

  return (
    <FormDialog
      description={
        givenUser
          ? t('assignRole.description', { name: givenUser.name })
          : t('assignRole.ofRole', { name: role })
      }
      ready={ready && roleId !== '' && userId !== ''}
      submit={() => assignRole(userId, roleId, scope)}
      submitLabel={t('assignRole.submit')}
      title={t('assignRole.title')}
      onClose={onClose}
      onDone={() => notify(t('done.assignRole', { name: role }))}
    >
      {givenUser ? (
        <Choice
          label={t('role_one')}
          options={roles}
          placeholder={t('assignRole.choose')}
          value={roleId}
          onChange={setRoleId}
        />
      ) : (
        <Choice
          label={t('user')}
          options={users.map(({ id, name }) => [id, name] as const)}
          placeholder={t('assignRole.chooseUser')}
          value={userId}
          onChange={setUserId}
        />
      )}
      {fields}
    </FormDialog>
  );
}
