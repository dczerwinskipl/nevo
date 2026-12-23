import { MenuItem } from '@nevo/ui';
import { Link, useNavigate } from '@tanstack/react-router';
import { Shield } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import type { Role } from './api';
import { useHolders, usePermissions, useRoles } from './data';
import { AssignRoleDialog, CreateRoleDialog } from './forms';
import { useFormat } from './format';
import { List, Row, rowLink } from './list';
import { applicationOf, roleDescription } from './made-up';
import { Faces, LoadingRows, Page } from './parts';

const columns =
  '@min-[48rem]/page:grid-cols-[minmax(0,1fr)_11rem_11rem] @min-[48rem]/page:items-center';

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
        actions: error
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
        <List columns={columns} heads={[t('role_one'), t('users'), t('applications')]}>
          {sorted.map((role) => {
            const name = format.role(role);

            return (
              <Row
                cells={[
                  <Faces key="who" names={holders(role.roleId).map(({ user }) => user.name)} />,
                  where(role) || '–',
                ]}
                columns={columns}
                key={role.roleId}
                link={
                  <Link className={rowLink} params={{ roleId: role.roleId }} to="/roles/$roleId">
                    {name}
                  </Link>
                }
                menu={
                  <>
                    <MenuItem onSelect={() => setAssigning(role.roleId)}>{t('assignToUser')}</MenuItem>
                    <MenuItem onSelect={() => setCreating(role)}>{t('duplicate')}</MenuItem>
                  </>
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
      {assigning ? (
        <AssignRoleDialog roleId={assigning} onClose={() => setAssigning(undefined)} />
      ) : null}
    </Page>
  );
}
