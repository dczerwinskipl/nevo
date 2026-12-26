import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { DetailPage } from '../../../shared/page/DetailPage';
import { PageTabs } from '../../../shared/page/PageTabs';
import { AccessTab } from '../../access';
import { actionsFor, type UserAction } from '../action/actions';
import { UserActionDialog } from '../action/UserActionDialog';
import { useUsers } from '../read-model';
import { CredentialsTab } from './CredentialsTab';
import { DetailsTab } from './DetailsTab';
import { type UserTab, userTabs } from './tabs';
import { UserHeading } from './UserHeading';

const route = getRouteApi('/users/$userId');

export function UserPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { userId } = route.useParams();
  const { tab = 'details' }: { tab?: UserTab } = route.useSearch();
  const { error, pending, refetch, users } = useUsers();
  const [action, setAction] = useState<UserAction>();
  const user = users.find(({ id }) => id === userId);

  return (
    <DetailPage
      actions={
        user &&
        actionsFor(user)
          // The page says the two main actions itself, next to the user.
          .filter((item) => item !== 'reset-password' && item !== 'reactivate')
          .map((item) => ({
            id: item,
            label: t(`action.${item}`),
            tone: item === 'delete' ? 'danger' : undefined,
            onPress: () => setAction(item),
          }))
      }
      content={
        user ? (
          <div className="grid grid-cols-1 gap-6">
            <UserHeading user={user} onAction={setAction} />
            <PageTabs label={t('user')} tabs={userTabs.map((key) => [key, t(`tab.${key}`)])} value={tab}>
              {tab === 'details' ? <DetailsTab user={user} /> : null}
              {tab === 'access' ? <AccessTab user={user} /> : null}
              {tab === 'credentials' ? <CredentialsTab user={user} onAction={setAction} /> : null}
            </PageTabs>
          </div>
        ) : undefined
      }
      error={error}
      missing={{ icon: 'users', title: t('noUser') }}
      name={user?.name}
      parent={{ name: t('users'), onOpen: () => void navigate({ to: '/users' }) }}
      pending={pending}
      title={t('user')}
      onRetry={refetch}
    >
      {action && user ? (
        <UserActionDialog
          action={action}
          user={user}
          onClose={() => setAction(undefined)}
          // Nobody goes back to a user who is gone.
          onDone={() => {
            if (action === 'delete') {
              void navigate({ to: '/users', replace: true });
            }
          }}
        />
      ) : null}
    </DetailPage>
  );
}
