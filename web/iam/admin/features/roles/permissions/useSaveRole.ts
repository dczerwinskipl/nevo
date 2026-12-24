import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { useFormat } from '../../../shared/format';
import { useNotify } from '../../../shared/notify';
import { changeRole, type Role } from '../api';
import type { RoleDraft } from './useRoleDraft';

export function useSaveRole(role: Role, { allowed, reset }: RoleDraft) {
  const { t } = useTranslation();
  const format = useFormat();
  const notify = useNotify();
  const queries = useQueryClient();

  return useMutation({
    mutationFn: async () => {
      const permissions = [...allowed];
      await changeRole(role.roleId, permissions);

      return { roleId: role.roleId, name: format.role(role), permissions, done: reset };
    },
    onSuccess: async ({ done, name, permissions, roleId }) => {
      // The saved state is there before the draft goes, so the old one does not show up in between.
      queries.setQueryData<Role[]>(['roles'], (roles) =>
        roles?.map((item) => (item.roleId === roleId ? { ...item, permissions } : item)),
      );
      done();
      notify(t('done.changeRole', { name }));
      // A role is in the access of its users, in the effective permissions and in the log.
      await queries.invalidateQueries();
    },
  });
}
