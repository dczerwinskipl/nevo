import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { useFormat } from '../../../shared/format';
import { useNotify } from '../../../shared/notify';
import { changeRole, type Role } from '../api';

export function useSaveRole() {
  const { t } = useTranslation();
  const format = useFormat();
  const notify = useNotify();
  const queries = useQueryClient();

  return useMutation({
    mutationFn: ({ allowed, role }: { allowed: ReadonlySet<string>; role: Role }) =>
      changeRole(role.roleId, [...allowed]),
    onSuccess: async (_, { role }) => {
      notify(t('done.changeRole', { name: format.role(role) }));
      await queries.invalidateQueries();
    },
  });
}
