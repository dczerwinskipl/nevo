import { Button, EmptyState, InlineNote } from '@nevo/ui';
import { type CSSProperties, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { List } from '../../../shared/page/list';
import { useFilters } from '../../../shared/page/useFilters';
import { useMissing } from '../../../shared/useMissing';
import type { UserAction } from '../action/actions';
import { UserActionDialog } from '../action/UserActionDialog';
import type { User } from '../read-model';
import { columns, shows, widths } from './columns';
import { filterUsers, noFilters } from './filters';
import { UserFilterBar } from './UserFilterBar';
import { UserRow } from './UserRow';
import { useRoleNames } from './useRoleNames';

export function UserList({ users }: { users: User[] }) {
  const { t } = useTranslation();
  const missing = useMissing()('missing.some', 'access', 'roles', 'events');
  const filters = useFilters(noFilters);
  const roles = useRoleNames(users);
  const [asked, setAsked] = useState<{ action: UserAction; user: User }>();
  const shown = filterUsers(users, filters.value);

  return (
    <div className="grid min-w-0 grid-cols-1 gap-5">
      <UserFilterBar users={users} value={filters.value} onChange={filters.change} />
      {missing ? (
        <InlineNote>{[missing, shows.events() ? '' : t('missing.invited')].join(' ').trim()}</InlineNote>
      ) : null}
      {shown.length === 0 ? (
        <EmptyState
          actions={
            <Button variant="secondary" onClick={filters.clear}>
              {t('search.clear')}
            </Button>
          }
          description={t('search.emptyHint')}
          icon="search"
          title={t('search.empty')}
          variant="pane"
        />
      ) : (
        <List
          columns={columns}
          heads={[
            t('user'),
            ...(shows.roles() ? [t('role_one')] : []),
            ...(shows.events() ? [t('lastSignIn')] : []),
            'MFA',
            t('accountStatus'),
          ]}
          style={{ '--user-columns': widths() } as CSSProperties}
        >
          {shown.map((user) => (
            <UserRow
              key={user.id}
              roles={roles.get(user.id)}
              user={user}
              onAction={(action) => setAsked({ action, user })}
            />
          ))}
        </List>
      )}
      {asked ? <UserActionDialog {...asked} onClose={() => setAsked(undefined)} /> : null}
    </div>
  );
}
