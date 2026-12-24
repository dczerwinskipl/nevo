import { Typography } from '@nevo/ui';
import { Link } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { Faces } from '../../../shared/Avatar';
import { useFormat } from '../../../shared/format';
import { Section } from '../../../shared/page/Section';
import { useHolders } from '../../access/read-model';
import { useRoleSummary } from '../../roles';
import { usePermissions, useRoles } from '../../roles/read-model';
import { rolesOf } from './rolesOf';

export function RolesWithAccess({ application }: { application: string }) {
  const { t } = useTranslation();
  const format = useFormat();
  const permissions = usePermissions();
  const all = useRoles();
  const pending = all.isPending || permissions.isPending;
  const roles = rolesOf(application, all.data ?? [], permissions.data ?? [])
    .map((role) => ({ name: format.role(role), role }))
    .sort((a, b) => a.name.localeCompare(b.name));
  const { error, holders, pending: counting } = useHolders();
  const summary = useRoleSummary();

  return (
    <Section empty={!pending && roles.length === 0 && t('noRolesWithAccess')} title={t('rolesWithAccess')}>
      {roles.map(({ name, role }) => (
        <li className="flex min-h-14 min-w-0 items-center gap-3 py-3" key={role.roleId}>
          <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-0.5 @min-[44rem]/page:grid-cols-[14rem_minmax(0,1fr)] @min-[44rem]/page:items-center">
            <Typography as="h3" variant="title-sm">
              <Link params={{ roleId: role.roleId }} to="/roles/$roleId">
                {name}
              </Link>
            </Typography>
            <Typography as="div" className="text-content-secondary" variant="body-sm">
              {summary(role)}
            </Typography>
          </div>
          <Typography as="div" className="shrink-0 text-content-secondary" variant="body-sm">
            <Faces
              names={error || counting ? undefined : holders(role.roleId).map(({ user }) => user.name)}
            />
          </Typography>
        </li>
      ))}
    </Section>
  );
}
