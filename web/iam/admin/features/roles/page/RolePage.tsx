import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { Shield } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useFormat } from '../../../shared/format';
import { DetailPage } from '../../../shared/page/DetailPage';
import { PageTabs } from '../../../shared/page/PageTabs';
import { Heading } from '../../../shared/page/Section';
import { may } from '../../../shared/rights';
import { CreateRoleDialog } from '../create/CreateRoleDialog';
import { RolePermissions } from '../permissions/RolePermissions';
import { useRoleEdit } from '../permissions/useRoleEdit';
import { usePermissions, useRoles } from '../read-model';
import { useRoleSummary } from '../useRoleSummary';
import { RoleUsers } from '../users/RoleUsers';
import { type RoleTab, roleTabs } from './tabs';

const route = getRouteApi('/roles/$roleId');

export function RolePage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const { roleId } = route.useParams();
  const { tab = 'permissions' }: { tab?: RoleTab } = route.useSearch();
  const roles = useRoles();
  const permissions = usePermissions();
  const summary = useRoleSummary();
  const role = roles.data?.find((item) => item.roleId === roleId);
  // Kept above the page: neither its tabs nor a turned phone, which gets another layout, lose a change or a save.
  const edit = useRoleEdit(role);
  const [copying, setCopying] = useState(false);

  return (
    <DetailPage
      actions={
        role && may('manageRoles')
          ? [{ id: 'copy', label: t('duplicate'), onPress: () => setCopying(true) }]
          : undefined
      }
      content={
        role && permissions.data ? (
          <div className="grid grid-cols-1 gap-6">
            <Heading name={format.role(role)} summary={summary(role)} />
            <PageTabs
              label={t('role_one')}
              tabs={roleTabs.map((key) => [key, t(`roleTab.${key}`)])}
              value={tab}
            >
              {tab === 'permissions' ? (
                <RolePermissions edit={edit} role={role} />
              ) : (
                <RoleUsers role={role} />
              )}
            </PageTabs>
          </div>
        ) : undefined
      }
      error={roles.error ?? permissions.error}
      missing={{ icon: Shield, title: t('noRole') }}
      name={role && format.role(role)}
      parent={{ name: t('roles'), onOpen: () => void navigate({ to: '/roles' }) }}
      pending={roles.isPending || permissions.isPending}
      title={t('role_one')}
      onRetry={() => Promise.all([roles.refetch(), permissions.refetch()])}
    >
      {copying && role ? <CreateRoleDialog from={role} onClose={() => setCopying(false)} /> : null}
    </DetailPage>
  );
}
