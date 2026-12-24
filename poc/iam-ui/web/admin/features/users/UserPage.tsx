import { Badge, Button, EmptyState, Tabs, Typography } from '@nevo/ui';
import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { type ReactNode, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { mayHaveExpired } from '../../made-up';
import { Avatar } from '../../shared/Avatar';
import { LoadingRows, Page, tabListClass, useTrail } from '../../shared/Page';
import { useFormat } from '../../shared/format';
import { may } from '../../shared/rights';
import { useBack } from '../../shared/useBack';
import { CredentialsTab } from './CredentialsTab';
import { DetailsTab } from './DetailsTab';
import { UserActionDialog } from './UserActionDialog';
import { AccessTab } from './access/AccessTab';
import { actionKey, actionsFor, type UserAction } from './actions';
import { type User, useUsers } from './data';
import { statusTone } from './status';

export const userTabs = ['details', 'access', 'credentials'] as const;

export type UserTab = (typeof userTabs)[number];

const route = getRouteApi('/users/$userId');

export function UserPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { userId } = route.useParams();
  const { error, pending, refetch, users } = useUsers();
  const user = users.find(({ id }) => id === userId);
  const [action, setAction] = useState<UserAction>();
  const toUsers = () => void navigate({ to: '/users' });
  const back = useBack(t('users'), toUsers);
  const trail = useTrail(t('users'), toUsers, user?.name);

  return (
    <Page
      back={back}
      contentClassName="py-6"
      error={error}
      header={{
        // The page says the two main actions itself, next to the user.
        actions: user
          ? [
              ...actionsFor(user)
                .filter((item) => item !== 'reset-password' && item !== 'reactivate')
                .map((item) => ({
                  id: item,
                  label: t(`action.${item}`),
                  tone: item === 'delete' ? ('danger' as const) : undefined,
                  onPress: () => setAction(item),
                })),
            ]
          : undefined,
        as: 'span',
        identityContent: trail,
        title: t('user'),
      }}
      onRetry={refetch}
    >
      {user ? (
        <Content user={user} onAction={setAction} />
      ) : pending ? (
        <LoadingRows />
      ) : (
        <EmptyState
          actions={
            <Button variant="secondary" onClick={back.onBack}>
              {back.label}
            </Button>
          }
          icon="users"
          title={t('noUser')}
          variant="pane"
        />
      )}
      <UserActionDialog
        action={action}
        user={user}
        onClose={() => setAction(undefined)}
        // Nobody goes back to a user who is gone.
        onDone={(done) => done === 'delete' && void navigate({ to: '/users', replace: true })}
      />
    </Page>
  );
}

function Content({ onAction, user }: { onAction: (action: UserAction) => void; user: User }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { tab = 'details' }: { tab?: UserTab } = route.useSearch();
  const content: Record<UserTab, ReactNode> = {
    details: <DetailsTab user={user} />,
    access: <AccessTab user={user} />,
    credentials: <CredentialsTab user={user} onAction={onAction} />,
  };
  const main = user.status === 'inactive' ? 'reactivate' : 'reset-password';

  return (
    <div className="grid grid-cols-1 gap-6">
      {/* Who this is, what is wrong and the way to fix it, in one place above every tab. */}
      <div className="flex min-w-0 flex-wrap items-center justify-between gap-x-6 gap-y-4">
        <div className="flex min-w-0 items-center gap-4">
          <Avatar name={user.name} size="lg" />
          <div className="grid min-w-0 gap-1.5">
            <Typography as="h1" className="[overflow-wrap:anywhere]" variant="title-lg">
              {user.name}
            </Typography>
            <div className="flex flex-wrap items-center gap-x-2.5 gap-y-1.5">
              <Badge tone={statusTone[user.status]}>{t(`status.${user.status}`)}</Badge>
              <Typography as="div" className="text-content-secondary" variant="body-sm">
                <StatusReason user={user} />
              </Typography>
            </div>
          </div>
        </div>
        {actionsFor(user).includes(main) ? (
          <Button
            variant={user.status === 'locked' || user.status === 'inactive' ? 'primary' : 'secondary'}
            onClick={() => onAction(main)}
          >
            {t(`action.${actionKey(main, user)}`)}
          </Button>
        ) : null}
      </div>
      <Tabs
        className="gap-5"
        value={tab}
        onValueChange={(next) =>
          void navigate({
            to: '/users/$userId',
            params: { userId: user.id },
            search: { tab: next as UserTab },
            replace: true,
          })
        }
      >
        <Tabs.List aria-label={t('user')} className={tabListClass}>
          {userTabs.map((key) => (
            <Tabs.Trigger key={key} value={key}>
              {t(`tab.${key}`)}
            </Tabs.Trigger>
          ))}
        </Tabs.List>
        <Tabs.Content value={tab}>{content[tab]}</Tabs.Content>
      </Tabs>
    </div>
  );
}

function StatusReason({ user }: { user: User }) {
  const { t } = useTranslation();
  const format = useFormat();
  /** Some time ago, when the log still knows it. */
  const since = (action: string) => {
    const event = user.events.find((entry) => entry.action === action);

    return event && format.ago(event.recordedAt);
  };

  switch (user.status) {
    case 'locked':
      return [since('account.locked-out'), t('reason.locked')].filter(Boolean).join(', ');
    case 'invited':
    case 'reset':
      return user.linkSentAt
        ? t(`reason.${user.status}${mayHaveExpired(user.linkSentAt) ? 'Expired' : ''}`, {
            when: format.ago(user.linkSentAt),
          })
        : t('password.unset');
    case 'inactive':
      return since('account.deactivated');
    case 'active':
      if (!may('events')) {
        return null;
      }

      return user.lastSignIn
        ? t('reason.active', { when: format.ago(user.lastSignIn) })
        : t('reason.neverSignedIn');
  }
}
