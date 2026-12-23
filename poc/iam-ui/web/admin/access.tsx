import {
  Button,
  EmptyState,
  Icon,
  MenuItem,
  OverflowMenu,
  Typography,
  type IconGlyph,
} from '@nevo/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { KeySquare, Shield } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { revokeAssignment, revokeGrant, type Scope } from './api';
import {
  byApplication,
  mergeHeld,
  useAccess,
  usePermissions,
  useRoles,
  useUsers,
  type User,
} from './data';
import { AssignRoleDialog, GrantPermissionDialog, ScopeDialog } from './forms';
import { useFormat } from './format';
import { applicationOf } from './made-up';
import { useNotify } from './notify';
import {
  Act,
  ActionError,
  AppTile,
  Entry,
  Heading,
  LoadingRows,
  Page,
  ScopeText,
  Section,
  Sections,
  useTrail,
} from './parts';

interface Item {
  id: string;
  kind: 'role' | 'permission';
  name: string;
  scope: Scope;
  sourceIds: string[];
}

function useAccessNames() {
  const format = useFormat();
  const roles = useRoles();
  const permissions = usePermissions();

  return {
    error: roles.error ?? permissions.error,
    pending: roles.isPending || permissions.isPending,
    role(id: string) {
      const role = roles.data?.find(({ roleId }) => roleId === id);

      return role ? format.role(role) : id;
    },
    permission(id: string) {
      const permission = permissions.data?.find((item) => item.permission === id);

      return permission ? format.permission(permission) : id;
    },
    application(id: string) {
      const permission = permissions.data?.find((item) => item.permission === id);

      return permission && applicationOf(permission);
    },
  };
}

/** What was given to the user: here it is changed. Everything it adds up to is on `EffectivePage`. */
export function AccessTab({ user }: { user: User }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const queries = useQueryClient();
  const access = useAccess(user.id);
  const names = useAccessNames();
  const [dialog, setDialog] = useState<'role' | 'permission' | Item>();
  const remove = useMutation({
    mutationFn: async ({ kind, sourceIds }: Item) => {
      for (const id of sourceIds) {
        await (kind === 'role' ? revokeAssignment : revokeGrant)(id);
      }
    },
    onSuccess: (_, { kind, name }) =>
      notify(t(kind === 'role' ? 'done.revokeRole' : 'done.revokeGrant', { name })),
    // Also after a refusal: a part of it may be gone already.
    onSettled: () => queries.invalidateQueries(),
  });
  const error = access.error ?? names.error;
  if (error) {
    return <ActionError error={error} />;
  }
  if (!access.data || names.pending) {
    return <LoadingRows rows={3} />;
  }
  const { assignments, effectiveGrants, grants } = access.data;
  const menu = (item: Item) => (
    <OverflowMenu label={item.name} size="sm" triggerLabel={t('actionsOf', { name: item.name })}>
      {Object.keys(item.scope.dimensions).length ? (
        <MenuItem onSelect={() => setDialog(item)}>{t('changeScope.title')}</MenuItem>
      ) : null}
      <MenuItem tone="danger" onSelect={() => remove.mutate(item)}>
        {t(item.kind === 'role' ? 'removeRole' : 'removePermission')}
      </MenuItem>
    </OverflowMenu>
  );
  const roles: Item[] = mergeHeld(
    assignments,
    ({ roleId }) => roleId,
    ({ assignmentId }) => assignmentId,
  ).map(({ id, scope, sources }) => ({
    id,
    kind: 'role',
    name: names.role(id),
    scope,
    sourceIds: sources.map(({ assignmentId }) => assignmentId),
  }));
  const direct: Item[] = mergeHeld(
    grants,
    ({ permission }) => permission,
    ({ grantId }) => grantId,
  ).map(({ id, scope, sources }) => ({
    id,
    kind: 'permission',
    name: names.permission(id),
    scope,
    sourceIds: sources.map(({ grantId }) => grantId),
  }));
  const allowed = [...new Set(effectiveGrants.map(({ permission }) => permission))];
  const close = () => setDialog(undefined);

  return (
    <Sections>
      {remove.error ? <ActionError error={remove.error} /> : null}
      <Section
        action={
          <Act leadingIcon="plus" onClick={() => setDialog('role')}>
            {t('assignRole.title')}
          </Act>
        }
        empty={roles.length === 0 && t('noRoles')}
        title={t('roles')}
      >
        {roles.map((item) => (
          <Entry
            action={menu(item)}
            detail={<ScopeText scope={item.scope} />}
            icon={Shield}
            key={item.sourceIds[0]}
            title={item.name}
          />
        ))}
      </Section>
      <Section
        action={
          <Act aria-label={t('grant.title')} leadingIcon="plus" onClick={() => setDialog('permission')}>
            {t('grant.submit')}
          </Act>
        }
        empty={direct.length === 0 && t('noGrants')}
        title={t('directPermissions')}
      >
        {direct.map((item) => (
          <Entry
            action={menu(item)}
            detail={<ScopeText scope={item.scope} />}
            icon={KeySquare}
            key={item.sourceIds[0]}
            note={names.application(item.id)}
            title={item.name}
          />
        ))}
      </Section>
      <Section
        action={
          allowed.length ? (
            <Act
              onClick={() =>
                void navigate({ to: '/users/$userId/permissions', params: { userId: user.id } })
              }
            >
              {t('show')}
            </Act>
          ) : undefined
        }
        empty={
          allowed.length
            ? t('effectiveSummary', {
                count: allowed.length,
                applications: [...new Set(allowed.map(names.application).filter(Boolean))].join(', '),
              })
            : t('noAccess')
        }
        title={t('effectivePermissions')}
      >
        {null}
      </Section>
      {dialog === 'role' ? <AssignRoleDialog user={user} onClose={close} /> : null}
      {dialog === 'permission' ? <GrantPermissionDialog user={user} onClose={close} /> : null}
      {typeof dialog === 'object' ? (
        <ScopeDialog access={dialog} kind={dialog.kind} name={dialog.name} user={user} onClose={close} />
      ) : null}
    </Sections>
  );
}

const route = getRouteApi('/users/$userId/permissions');

/** What the user can do in the end, only to read: each permission, for whom, and everything it comes from. */
export function EffectivePage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const { userId } = route.useParams();
  const { users } = useUsers();
  const access = useAccess(userId);
  const permissions = usePermissions();
  const names = useAccessNames();
  const user = users.find(({ id }) => id === userId);
  const toUser = () =>
    void navigate({ to: '/users/$userId', params: { userId }, search: { tab: 'access' } });
  const trail = useTrail(user?.name ?? '…', toUser, t('effectivePermissions'));
  const effective = mergeHeld(
    access.data?.effectiveGrants ?? [],
    ({ permission }) => permission,
    ({ sourceId }) => sourceId,
  );
  const applications = byApplication(permissions.data ?? [])
    .map(
      ([application, items]) =>
        [
          application,
          items.flatMap(({ permission }) => effective.filter(({ id }) => id === permission)),
        ] as const,
    )
    .filter(([, items]) => items.length > 0);

  return (
    <Page
      back={{ label: t('backToUser'), onBack: toUser }}
      contentClassName="py-6"
      error={access.error ?? names.error}
      header={{ as: 'span', identityContent: trail, title: user?.name ?? t('user') }}
      onRetry={access.refetch}
    >
      {!access.data || names.pending ? (
        <LoadingRows />
      ) : (
        <div className="grid grid-cols-1 gap-4">
          <Heading name={t('effectivePermissions')} summary={t('effectiveHint')} />
          {applications.length ? (
            <ul className="m-0 list-none divide-y divide-border-subtle p-0">
              {applications.map(([application, items]) => (
                <li
                  className="grid grid-cols-1 gap-x-6 gap-y-4 py-5 @min-[44rem]/page:grid-cols-[14rem_minmax(0,1fr)]"
                  key={application}
                >
                  <div className="flex items-center gap-3 self-start">
                    <AppTile name={application} />
                    <Typography as="h2" variant="title-sm">
                      {application}
                    </Typography>
                  </div>
                  <ul className="m-0 ml-12 grid min-w-0 list-none grid-cols-1 gap-5 p-0 @min-[44rem]/page:ml-0 @min-[44rem]/page:pt-1.5">
                    {items.map(({ id, scope, sources }) => {
                      const from = [
                        ...mergeHeld(
                          sources.filter(({ roleId }) => roleId),
                          ({ roleId }) => roleId!,
                          ({ sourceId }) => sourceId,
                        ).map((part) => ({ ...part, icon: Shield, name: names.role(part.id) })),
                        ...mergeHeld(
                          sources.filter(({ roleId }) => !roleId),
                          () => id,
                          ({ sourceId }) => sourceId,
                        ).map((part) => ({ ...part, icon: KeySquare, name: t('direct') })),
                      ];

                      return (
                        <li
                          className="grid min-w-0 grid-cols-1 gap-x-6 gap-y-1.5 @min-[44rem]/page:grid-cols-2"
                          key={sources[0]!.sourceId}
                        >
                          <div className="grid min-w-0 content-start gap-0.5">
                            <Typography as="h3" variant="body-md">
                              {names.permission(id)}
                            </Typography>
                            <Typography as="div" className="text-content-secondary" variant="body-sm">
                              {format.scope(scope).map((part) => (
                                <div key={part.name}>{`${part.name}: ${part.values}`}</div>
                              ))}
                            </Typography>
                          </div>
                          <ul className="m-0 grid min-w-0 list-none content-start gap-1.5 p-0 @min-[44rem]/page:pt-px">
                            {from.map((part) => (
                              <Source
                                icon={part.icon}
                                key={part.sources[0]!.sourceId}
                                name={part.name}
                                // One source gives all of it, so its scope is the one on the left.
                                scope={from.length > 1 ? format.scope(part.scope).map(({ values }) => values).join('; ') : ''}
                              />
                            ))}
                          </ul>
                        </li>
                      );
                    })}
                  </ul>
                </li>
              ))}
            </ul>
          ) : (
            <EmptyState
              actions={
                <Button variant="secondary" onClick={toUser}>
                  {t('backToUser')}
                </Button>
              }
              icon={KeySquare}
              title={t('noAccess')}
              variant="pane"
            />
          )}
        </div>
      )}
    </Page>
  );
}

const Source = ({ icon, name, scope }: { icon: IconGlyph; name: string; scope: string }) => (
  <Typography as="li" className="flex min-w-0 items-start gap-2 text-content-secondary" variant="body-sm">
    <span className="flex h-[1lh] shrink-0 items-center">
      <Icon name={icon} size="sm" />
    </span>
    <span className="min-w-0">
      <span className="text-content-primary">{name}</span>
      {scope ? `, ${scope}` : null}
    </span>
  </Typography>
);
