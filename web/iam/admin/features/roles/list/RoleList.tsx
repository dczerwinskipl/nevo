import { MenuItem } from '@nevo/ui';
import { Link } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { applicationOf } from '../../../made-up';
import { Faces } from '../../../shared/Avatar';
import { useFormat } from '../../../shared/format';
import { List, Row, rowLink } from '../../../shared/page/list';
import { may } from '../../../shared/rights';
import { useHolders } from '../../access/read-model';
import { type Permission, type Role, usePermissions } from '../read-model';
import { useRoleSummary } from '../useRoleSummary';

export interface RoleAction {
  kind: 'assign' | 'copy';
  role: Role;
}

const columns = '@min-[48rem]/page:grid-cols-[minmax(0,1fr)_11rem_11rem] @min-[48rem]/page:items-center';

const withoutUsers = '@min-[48rem]/page:grid-cols-[minmax(0,1fr)_11rem] @min-[48rem]/page:items-center';

/** Where the role allows something. */
const applicationsOf = (role: Role, permissions: Permission[]) => [
  ...new Set(
    permissions.filter(({ permission }) => role.permissions.includes(permission)).map(applicationOf),
  ),
];

export function RoleList({ onAction, roles }: { onAction: (action: RoleAction) => void; roles: Role[] }) {
  const { t } = useTranslation();
  const format = useFormat();
  const permissions = usePermissions();
  const { error, holders, pending } = useHolders();
  const summary = useRoleSummary();
  const showsUsers = may('users', 'access');
  const assigns = showsUsers && may('manageAccess');
  const copies = may('manageRoles');
  const grid = showsUsers ? columns : withoutUsers;

  return (
    <List columns={grid} heads={[t('role_one'), ...(showsUsers ? [t('users')] : []), t('applications')]}>
      {roles.map((role) => {
        const name = format.role(role);

        return (
          <Row
            cells={[
              ...(showsUsers
                ? [
                    <Faces
                      key="who"
                      names={error || pending ? undefined : holders(role.roleId).map(({ user }) => user.name)}
                    />,
                  ]
                : []),
              applicationsOf(role, permissions.data ?? []).join(', ') || '–',
            ]}
            columns={grid}
            key={role.roleId}
            link={
              <Link className={rowLink} params={{ roleId: role.roleId }} to="/roles/$roleId">
                {name}
              </Link>
            }
            menu={
              assigns || copies ? (
                <>
                  {assigns ? (
                    <MenuItem onSelect={() => onAction({ kind: 'assign', role })}>
                      {t('assignToUser')}
                    </MenuItem>
                  ) : null}
                  {copies ? (
                    <MenuItem onSelect={() => onAction({ kind: 'copy', role })}>{t('duplicate')}</MenuItem>
                  ) : null}
                </>
              ) : undefined
            }
            sub={summary(role)}
            title={name}
          />
        );
      })}
    </List>
  );
}
