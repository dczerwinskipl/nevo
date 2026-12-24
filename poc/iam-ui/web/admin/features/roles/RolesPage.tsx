import { MenuItem } from '@nevo/ui';
import { Link, useNavigate } from '@tanstack/react-router';
import { Shield } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { applicationOf } from '../../made-up';
import { Faces } from '../../shared/Avatar';
import { LoadingRows, Page } from '../../shared/Page';
import { useFormat } from '../../shared/format';
import { List, Row, rowLink } from '../../shared/list';
import { may } from '../../shared/rights';
import { AssignRoleDialog } from '../users/access/AssignRoleDialog';
import { useHolders } from '../users/access/data';
import { CreateRoleDialog } from './CreateRoleDialog';
import type { Role } from './api';
import { usePermissions, useRoles } from './data';
import { useRoleSummary } from './useRoleSummary';

const columns = '@min-[48rem]/page:grid-cols-[minmax(0,1fr)_11rem_11rem] @min-[48rem]/page:items-center';

const withoutUsers = '@min-[48rem]/page:grid-cols-[minmax(0,1fr)_11rem] @min-[48rem]/page:items-center';

export function RolesPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const permissions = usePermissions();
  const roles = useRoles();
  const { holders } = useHolders();
  const summary = useRoleSummary();
  const [creating, setCreating] = useState<Role | 'new'>();
  const [assigning, setAssigning] = useState<string>();
  const error = roles.error ?? permissions.error;
  const showsUsers = may('users', 'access');
  const assigns = showsUsers && may('manageAccess');
  const changes = may('manageRoles');
  const grid = showsUsers ? columns : withoutUsers;
  const sorted = roles.data?.toSorted((a, b) => format.role(a).localeCompare(format.role(b)));
  const where = (role: Role) =>
    [
      ...new Set(
        (permissions.data ?? [])
          .filter(({ permission }) => role.permissions.includes(permission))
          .map(applicationOf),
      ),
    ].join(', ');

  return (
    <Page
      error={error}
      header={{
        actions:
          error || !changes
            ? undefined
            : [
                {
                  id: 'create',
                  label: t('createRole.title'),
                  icon: 'plus',
                  primary: true,
                  onPress: () => setCreating('new'),
                },
              ],
        icon: Shield,
        title: t('roles'),
      }}
      onRetry={() => Promise.all([roles.refetch(), permissions.refetch()])}
    >
      {!sorted || permissions.isPending ? (
        <LoadingRows />
      ) : (
        <List columns={grid} heads={[t('role_one'), ...(showsUsers ? [t('users')] : []), t('applications')]}>
          {sorted.map((role) => {
            const name = format.role(role);

            return (
              <Row
                cells={[
                  ...(showsUsers
                    ? [<Faces key="who" names={holders(role.roleId).map(({ user }) => user.name)} />]
                    : []),
                  where(role) || '–',
                ]}
                columns={grid}
                key={role.roleId}
                link={
                  <Link className={rowLink} params={{ roleId: role.roleId }} to="/roles/$roleId">
                    {name}
                  </Link>
                }
                menu={
                  assigns || changes ? (
                    <>
                      {assigns ? (
                        <MenuItem onSelect={() => setAssigning(role.roleId)}>{t('assignToUser')}</MenuItem>
                      ) : null}
                      {changes ? (
                        <MenuItem onSelect={() => setCreating(role)}>{t('duplicate')}</MenuItem>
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
      )}
      {creating ? (
        <CreateRoleDialog
          from={
            creating === 'new'
              ? undefined
              : { name: format.role(creating), permissions: creating.permissions }
          }
          onClose={() => setCreating(undefined)}
          onDone={(roleId) => void navigate({ to: '/roles/$roleId', params: { roleId } })}
        />
      ) : null}
      {assigning ? <AssignRoleDialog roleId={assigning} onClose={() => setAssigning(undefined)} /> : null}
    </Page>
  );
}
