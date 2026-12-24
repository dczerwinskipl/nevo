import { MenuItem, OverflowMenu, Typography } from '@nevo/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Link } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { Avatar } from '../../shared/Avatar';
import { ActionError } from '../../shared/FormDialog';
import { LoadingRows } from '../../shared/Page';
import { Act, ScopeText, Section } from '../../shared/Section';
import { useFormat } from '../../shared/format';
import { useNotify } from '../../shared/notify';
import { AssignRoleDialog } from '../users/access/AssignRoleDialog';
import { ScopeDialog } from '../users/access/ScopeDialog';
import { revokeAssignment } from '../users/access/api';
import { useHolders } from '../users/access/data';
import type { Role } from './api';

export function RoleUsers({ role }: { role: Role }) {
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
