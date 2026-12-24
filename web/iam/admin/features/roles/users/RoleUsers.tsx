import { InlineNote, Typography } from '@nevo/ui';
import { Link } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { Avatar } from '../../../shared/Avatar';
import { useFormat } from '../../../shared/format';
import { LoadError } from '../../../shared/page/LoadError';
import { LoadingRows } from '../../../shared/page/LoadingRows';
import { Act, ScopeText, Section } from '../../../shared/page/Section';
import { may } from '../../../shared/rights';
import { useMissing } from '../../../shared/useMissing';
import { AccessActionDialog, AccessMenu, type AskedAccess, AssignRoleDialog, givenRole } from '../../access';
import { useHolders } from '../../access/read-model';
import type { User } from '../../users/read-model';
import type { Role } from '../read-model';

type RoleDialog = { action: 'assign' } | (AskedAccess & { user: User });

export function RoleUsers({ role }: { role: Role }) {
  const { t } = useTranslation();
  const format = useFormat();
  const { error, holders, pending, refetch } = useHolders();
  const [dialog, setDialog] = useState<RoleDialog>();
  const missing = useMissing()('missing.here', 'users', 'access');
  if (missing) {
    return <InlineNote>{missing}</InlineNote>;
  }
  // A list without some of the people would be taken for all of them.
  if (error) {
    return <LoadError error={error} onRetry={refetch} />;
  }
  if (pending) {
    return <LoadingRows rows={3} />;
  }
  const held = holders(role.roleId).map(({ user, ...item }) => ({
    access: givenRole(item, format.role(role)),
    user,
  }));
  const changes = may('manageAccess');
  const close = () => setDialog(undefined);

  return (
    <div className="grid grid-cols-1 gap-4">
      <Section
        action={
          changes ? (
            <Act leadingIcon="plus" onClick={() => setDialog({ action: 'assign' })}>
              {t('assignToUser')}
            </Act>
          ) : undefined
        }
        empty={held.length === 0 && t('noHolders')}
        title={held.length ? t('peopleCount', { count: held.length }) : t('users')}
      >
        {held.map(({ access, user }) => (
          <li className="flex min-w-0 items-center gap-3 py-3" key={access.sourceIds[0]}>
            <Avatar name={user.name} />
            <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-0.5 @min-[44rem]/page:grid-cols-[17rem_minmax(0,1fr)] @min-[44rem]/page:items-center">
              <Typography as="h3" className="[overflow-wrap:anywhere]" variant="title-sm">
                <Link params={{ userId: user.id }} search={{ tab: 'access' }} to="/users/$userId">
                  {user.name}
                </Link>
              </Typography>
              <Typography as="div" className="text-content-secondary" variant="body-sm">
                <ScopeText scope={access.scope} />
                {access.restricted ? <div>{t('restricted')}</div> : null}
              </Typography>
            </div>
            {changes ? (
              <AccessMenu access={access} name={user.name} onAsk={(asked) => setDialog({ ...asked, user })} />
            ) : null}
          </li>
        ))}
      </Section>
      {dialog?.action === 'assign' ? <AssignRoleDialog roleId={role.roleId} onClose={close} /> : null}
      {dialog && dialog.action !== 'assign' ? <AccessActionDialog {...dialog} onClose={close} /> : null}
    </div>
  );
}
