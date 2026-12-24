import { Button, EmptyState, Tabs } from '@nevo/ui';
import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { Shield } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { LoadingRows, Page, tabListClass, useTrail } from '../../shared/Page';
import { Heading } from '../../shared/Section';
import { useFormat } from '../../shared/format';
import { may } from '../../shared/rights';
import { useBack } from '../../shared/useBack';
import { CreateRoleDialog } from './CreateRoleDialog';
import { RolePermissions } from './RolePermissions';
import { RoleUsers } from './RoleUsers';
import type { Role } from './api';
import { usePermissions, useRoles } from './data';
import { useRoleSummary } from './useRoleSummary';

export const roleTabs = ['permissions', 'users'] as const;

export type RoleTab = (typeof roleTabs)[number];

const route = getRouteApi('/roles/$roleId');

export function RolePage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const { roleId } = route.useParams();
  const roles = useRoles();
  const permissions = usePermissions();
  const role = roles.data?.find((item) => item.roleId === roleId);
  const [copying, setCopying] = useState(false);
  // Kept above the page: neither its tabs nor a turned phone, which gets another layout, lose an unsaved change.
  // A saved change starts again from what IAM has now.
  const version = role && `${role.roleId} ${role.permissions.join()}`;
  const [draft, setDraft] = useState<{ allowed: Set<string>; version?: string }>();
  const allowed = draft && draft.version === version ? draft.allowed : new Set(role?.permissions);
  const toRoles = () => void navigate({ to: '/roles' });
  const back = useBack(t('roles'), toRoles);
  const trail = useTrail(t('roles'), toRoles, role && format.role(role));

  return (
    <Page
      back={back}
      contentClassName="py-6"
      error={roles.error ?? permissions.error}
      header={{
        actions:
          role && may('manageRoles')
            ? [{ id: 'copy', label: t('duplicate'), onPress: () => setCopying(true) }]
            : undefined,
        as: 'span',
        identityContent: trail,
        title: t('role_one'),
      }}
      onRetry={() => Promise.all([roles.refetch(), permissions.refetch()])}
    >
      {role && permissions.data ? (
        <Content allowed={allowed} role={role} onChange={(next) => setDraft({ allowed: next, version })} />
      ) : roles.isPending || permissions.isPending ? (
        <LoadingRows />
      ) : (
        <EmptyState
          actions={
            <Button variant="secondary" onClick={back.onBack}>
              {back.label}
            </Button>
          }
          icon={Shield}
          title={t('noRole')}
          variant="pane"
        />
      )}
      {copying && role ? (
        <CreateRoleDialog
          from={{ name: format.role(role), permissions: role.permissions }}
          onClose={() => setCopying(false)}
          onDone={(next) => void navigate({ to: '/roles/$roleId', params: { roleId: next } })}
        />
      ) : null}
    </Page>
  );
}

function Content({
  allowed,
  onChange,
  role,
}: {
  allowed: Set<string>;
  onChange: (allowed: Set<string>) => void;
  role: Role;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const { tab = 'permissions' }: { tab?: RoleTab } = route.useSearch();
  const summary = useRoleSummary();

  return (
    <div className="grid grid-cols-1 gap-6">
      <Heading name={format.role(role)} summary={summary(role)} />
      <Tabs
        className="gap-5"
        value={tab}
        onValueChange={(next) =>
          void navigate({
            to: '/roles/$roleId',
            params: { roleId: role.roleId },
            search: { tab: next as RoleTab },
            replace: true,
          })
        }
      >
        <Tabs.List aria-label={t('role_one')} className={tabListClass}>
          {roleTabs.map((key) => (
            <Tabs.Trigger key={key} value={key}>
              {t(`roleTab.${key}`)}
            </Tabs.Trigger>
          ))}
        </Tabs.List>
        <Tabs.Content value={tab}>
          {tab === 'permissions' ? (
            <RolePermissions allowed={allowed} role={role} onChange={onChange} />
          ) : (
            <RoleUsers role={role} />
          )}
        </Tabs.Content>
      </Tabs>
    </div>
  );
}
