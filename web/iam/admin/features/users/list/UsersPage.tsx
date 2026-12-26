import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { LoadingRows } from '../../../shared/page/LoadingRows';
import { Page } from '../../../shared/page/Page';
import { may } from '../../../shared/rights';
import { AddUserDialog } from '../invite/AddUserDialog';
import { useUsers } from '../read-model';
import { UserList } from './UserList';

export function UsersPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { error, pending, refetch, users } = useUsers();
  const [adding, setAdding] = useState(false);

  return (
    <Page
      error={error}
      header={{
        // Nobody adds users to a list they may not see.
        actions:
          error || !may('manageUsers')
            ? undefined
            : [
                {
                  id: 'add',
                  label: t('addUser.title'),
                  icon: 'plus',
                  primary: true,
                  onPress: () => setAdding(true),
                },
              ],
        icon: 'users',
        title: t('users'),
      }}
      onRetry={refetch}
    >
      {pending ? <LoadingRows rows={7} /> : <UserList users={users} />}
      {adding ? (
        <AddUserDialog
          onClose={() => setAdding(false)}
          onDone={(userId) => void navigate({ to: '/users/$userId', params: { userId } })}
        />
      ) : null}
    </Page>
  );
}
