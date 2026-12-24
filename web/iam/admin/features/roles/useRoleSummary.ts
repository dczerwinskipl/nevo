import { useTranslation } from 'react-i18next';

import { roleDescription } from '../../made-up';
import { useFormat } from '../../shared/format';
import type { Role } from './api';
import { usePermissions } from './data';

/** What the role is for: the description, or else what it allows. */
export function useRoleSummary() {
  const { t } = useTranslation();
  const format = useFormat();
  const permissions = usePermissions();

  return (role: Role): string => {
    const names = (permissions.data ?? [])
      .filter(({ permission }) => role.permissions.includes(permission))
      .map(format.permission);

    return t(roleDescription(role.roleId), { defaultValue: names.join(', ') || t('noPermissions') });
  };
}
