import { InlineNote, MenuItem, OverflowMenu } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { KeySquare, Shield } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { LoadError, LoadingRows } from '../../../shared/Page';
import { Act, Entry, ScopeText, Section, Sections } from '../../../shared/Section';
import { may } from '../../../shared/rights';
import { useMissing } from '../../../shared/useMissing';
import type { User } from '../data';
import { AssignRoleDialog } from './AssignRoleDialog';
import { GrantPermissionDialog } from './GrantPermissionDialog';
import { RemoveAccessDialog } from './RemoveAccessDialog';
import { ScopeDialog } from './ScopeDialog';
import { type Item, useAccessNames } from './accessNames';
import { isRestricted } from './api';
import { useAccess } from './data';
import { mergeHeld } from './held';

/** What was given to the user: here it is changed. Everything it adds up to is on `EffectivePage`. */
export function AccessTab({ user }: { user: User }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const access = useAccess(user.id);
  const names = useAccessNames();
  const [dialog, setDialog] = useState<'role' | 'permission' | Item>();
  const [removing, setRemoving] = useState<Item>();
  const missing = useMissing()('missing.here', 'access', 'roles', 'permissions');
  if (missing) {
    return <InlineNote>{missing}</InlineNote>;
  }
  const error = access.error ?? names.error;
  if (error) {
    return <LoadError error={error} onRetry={access.refetch} />;
  }
  if (!access.data || names.pending) {
    return <LoadingRows rows={3} />;
  }
  const { assignments, effectiveGrants, grants } = access.data;
  const changes = may('manageAccess');
  const menu = (item: Item) =>
    changes ? (
      <OverflowMenu label={item.name} size="sm" triggerLabel={t('actionsOf', { name: item.name })}>
        {Object.keys(item.scope.dimensions).length && !item.restricted ? (
          <MenuItem onSelect={() => setDialog(item)}>{t('changeScope.title')}</MenuItem>
        ) : null}
        <MenuItem tone="danger" onSelect={() => setRemoving(item)}>
          {t(item.kind === 'role' ? 'removeRole' : 'removePermission')}
        </MenuItem>
      </OverflowMenu>
    ) : undefined;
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
    restricted: isRestricted(sources),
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
      <Section
        action={
          changes ? (
            <Act leadingIcon="plus" onClick={() => setDialog('role')}>
              {t('assignRole.title')}
            </Act>
          ) : undefined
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
            note={item.restricted ? t('restricted') : undefined}
            title={item.name}
          />
        ))}
      </Section>
      <Section
        action={
          changes ? (
            <Act aria-label={t('grant.title')} leadingIcon="plus" onClick={() => setDialog('permission')}>
              {t('grant.submit')}
            </Act>
          ) : undefined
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
      {removing ? (
        <RemoveAccessDialog {...removing} user={user} onClose={() => setRemoving(undefined)} />
      ) : null}
    </Sections>
  );
}
