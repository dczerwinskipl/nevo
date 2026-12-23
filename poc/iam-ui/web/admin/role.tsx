import {
  Button,
  CheckboxField,
  EmptyState,
  MenuItem,
  OverflowMenu,
  Tabs,
  Typography,
  cn,
  useWorkspaceCapabilities,
} from '@nevo/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { getRouteApi, Link, useNavigate } from '@tanstack/react-router';
import { Shield } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { changeRole, revokeAssignment, type Role } from './api';
import { byApplication, useHolders, usePermissions, useRoles } from './data';
import { AssignRoleDialog, CreateRoleDialog, ScopeDialog } from './forms';
import { useFormat } from './format';
import { useNotify } from './notify';
import {
  Act,
  ActionError,
  AppTile,
  Avatar,
  Heading,
  LoadingRows,
  Page,
  ScopeText,
  Section,
  tabListClass,
  useTrail,
} from './parts';
import { useRoleSummary } from './roles';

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
  const toRoles = () => void navigate({ to: '/roles' });
  const trail = useTrail(t('roles'), toRoles, role && format.role(role));

  return (
    <Page
      back={{ label: t('backTo', { name: t('roles') }), onBack: toRoles }}
      contentClassName="py-6"
      error={roles.error ?? permissions.error}
      header={{
        actions: role ? [{ id: 'copy', label: t('duplicate'), onPress: () => setCopying(true) }] : undefined,
        as: 'span',
        identityContent: trail,
        title: t('role_one'),
      }}
      onRetry={() => Promise.all([roles.refetch(), permissions.refetch()])}
    >
      {role && permissions.data ? (
        // A saved change starts the form again from what IAM has now.
        <Content key={`${role.roleId} ${role.permissions.join()}`} role={role} />
      ) : roles.isPending || permissions.isPending ? (
        <LoadingRows />
      ) : (
        <EmptyState
          actions={
            <Button variant="secondary" onClick={toRoles}>
              {t('backTo', { name: t('roles') })}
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

function Content({ role }: { role: Role }) {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const { tab = 'permissions' }: { tab?: RoleTab } = route.useSearch();
  const summary = useRoleSummary();
  // Kept here, so looking at the users does not lose a change that is not saved yet.
  const [allowed, setAllowed] = useState<Set<string>>(() => new Set(role.permissions));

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
            <Permissions allowed={allowed} role={role} onChange={setAllowed} />
          ) : (
            <Users role={role} />
          )}
        </Tabs.Content>
      </Tabs>
    </div>
  );
}

/** What the role allows and what it does not, application by application. Saving appears with the first change. */
function Permissions({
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
  const notify = useNotify();
  const queries = useQueryClient();
  const permissions = usePermissions();
  const affected = useHolders().holders(role.roleId).length;
  const save = useMutation({
    mutationFn: () => changeRole(role.roleId, [...allowed]),
    onSuccess: async () => {
      notify(t('done.changeRole', { name: format.role(role) }));
      await queries.invalidateQueries();
    },
  });
  const changed =
    allowed.size !== role.permissions.length || role.permissions.some((id) => !allowed.has(id));
  const { supportsSplit } = useWorkspaceCapabilities();
  const toggle = (id: string) => {
    notify();
    onChange(new Set(allowed.has(id) ? [...allowed].filter((item) => item !== id) : [...allowed, id]));
  };

  return (
    <div className={cn('grid grid-cols-1 gap-2', changed && !supportsSplit && 'pb-16')}>
      {role.isSystem ? (
        <Typography className="pb-4 text-content-secondary" variant="body-sm">
          {t('systemRole')}
        </Typography>
      ) : null}
      <div className="divide-y divide-border-subtle">
        {byApplication(permissions.data ?? []).map(([application, items]) => (
          <section
            className="grid grid-cols-1 gap-x-6 gap-y-3 py-5 first:pt-1 @min-[44rem]/page:grid-cols-[16rem_minmax(0,1fr)]"
            key={application}
          >
            <div className="flex items-start gap-3">
              <AppTile name={application} />
              <div className="grid gap-0.5">
                <Typography as="h2" variant="title-sm">
                  {application}
                </Typography>
                <Typography as="div" className="text-content-secondary" variant="body-sm">
                  {t('ofAll', {
                    all: items.length,
                    some: items.filter(({ permission }) => allowed.has(permission)).length,
                  })}
                </Typography>
              </div>
            </div>
            <div className="ml-12 grid gap-3 @min-[44rem]/page:ml-0">
              {items.map((item) => (
                <CheckboxField
                  checked={allowed.has(item.permission)}
                  className="mt-0"
                  disabled={role.isSystem || save.isPending}
                  fieldClassName="items-center"
                  key={item.permission}
                  label={format.permission(item)}
                  onCheckedChange={() => toggle(item.permission)}
                />
              ))}
            </div>
          </section>
        ))}
      </div>
      <ActionError error={save.error} />
      {changed ? (
        <div
          className={cn(
            'bottom-0 flex flex-wrap items-center justify-between gap-3 border-t border-border-subtle bg-surface py-4',
            // The sheet of a phone hides its overflow, so nothing sticks inside it.
            supportsSplit ? 'sticky' : 'fixed inset-x-0 z-10 px-4',
          )}
        >
          <Typography as="div" className="text-content-secondary" variant="body-sm">
            {affected ? t('roleChange', { count: affected }) : null}
          </Typography>
          <div className="flex gap-2">
            <Button
              disabled={save.isPending}
              variant="secondary"
              onClick={() => onChange(new Set(role.permissions))}
            >
              {t('cancel')}
            </Button>
            <Button disabled={save.isPending} onClick={() => save.mutate()}>
              {t('saveChanges')}
            </Button>
          </div>
        </div>
      ) : null}
    </div>
  );
}

function Users({ role }: { role: Role }) {
  const { t } = useTranslation();
  const format = useFormat();
  const notify = useNotify();
  const queries = useQueryClient();
  const { holders, pending } = useHolders();
  const held = holders(role.roleId);
  type Holder = (typeof held)[number];
  const [dialog, setDialog] = useState<'assign' | Holder>();
  const name = format.role(role);
  const remove = useMutation({
    mutationFn: async ({ sources }: Holder) => {
      for (const { assignmentId } of sources) {
        await revokeAssignment(assignmentId);
      }
    },
    onSuccess: (_, { user }) => notify(t('done.revokeRoleOf', { user: user.name })),
    onSettled: () => queries.invalidateQueries(),
  });
  if (pending) {
    return <LoadingRows rows={3} />;
  }

  return (
    <div className="grid grid-cols-1 gap-4">
      <ActionError error={remove.error} />
      <Section
        action={
          <Act leadingIcon="plus" onClick={() => setDialog('assign')}>
            {t('assignToUser')}
          </Act>
        }
        empty={held.length === 0 && t('noHolders')}
        title={held.length ? t('peopleCount', { count: held.length }) : t('users')}
      >
        {held.map((holder) => (
          <li className="flex min-w-0 items-center gap-3 py-3" key={holder.sources[0]!.assignmentId}>
            <Avatar name={holder.user.name} />
            <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-0.5 @min-[44rem]/page:grid-cols-[17rem_minmax(0,1fr)] @min-[44rem]/page:items-center">
              <Typography as="h3" className="[overflow-wrap:anywhere]" variant="title-sm">
                <Link params={{ userId: holder.user.id }} search={{ tab: 'access' }} to="/users/$userId">
                  {holder.user.name}
                </Link>
              </Typography>
              <Typography as="div" className="text-content-secondary" variant="body-sm">
                <ScopeText scope={holder.scope} />
              </Typography>
            </div>
            <OverflowMenu
              label={holder.user.name}
              size="sm"
              triggerLabel={t('actionsOf', { name: holder.user.name })}
            >
              {Object.keys(holder.scope.dimensions).length ? (
                <MenuItem onSelect={() => setDialog(holder)}>{t('changeScope.title')}</MenuItem>
              ) : null}
              <MenuItem tone="danger" onSelect={() => remove.mutate(holder)}>
                {t('removeRole')}
              </MenuItem>
            </OverflowMenu>
          </li>
        ))}
      </Section>
      {dialog === 'assign' ? (
        <AssignRoleDialog roleId={role.roleId} onClose={() => setDialog(undefined)} />
      ) : null}
      {typeof dialog === 'object' ? (
        <ScopeDialog
          access={{
            id: role.roleId,
            scope: dialog.scope,
            sourceIds: dialog.sources.map(({ assignmentId }) => assignmentId),
          }}
          kind="role"
          name={name}
          user={dialog.user}
          onClose={() => setDialog(undefined)}
        />
      ) : null}
    </div>
  );
}
