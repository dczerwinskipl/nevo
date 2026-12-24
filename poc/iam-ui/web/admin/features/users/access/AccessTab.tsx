import { MenuItem, OverflowMenu } from '@nevo/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { KeySquare, Shield } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { ActionError } from '../../../shared/FormDialog';
import { LoadingRows } from '../../../shared/Page';
import { Act, Entry, ScopeText, Section, Sections } from '../../../shared/Section';
import { useNotify } from '../../../shared/notify';
import type { User } from '../data';
import { AssignRoleDialog } from './AssignRoleDialog';
import { GrantPermissionDialog } from './GrantPermissionDialog';
import { ScopeDialog } from './ScopeDialog';
import { type Item, useAccessNames } from './accessNames';
import { revokeAssignment, revokeGrant } from './api';
import { useAccess } from './data';
import { mergeHeld } from './held';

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
              onClick={() => void navigate({ to: '/users/$userId/permissions', params: { userId: user.id } })}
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
