import {
  Badge,
  Button,
  EmptyState,
  Tabs,
  Typography,
} from '@nevo/ui';
import { getRouteApi, useNavigate } from '@tanstack/react-router';
import {
  CalendarPlus,
  KeyRound,
  LogOut,
  Mail,
  ShieldCheck,
  UserRound,
} from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { actionKey, actionsFor, UserActionDialog, type UserAction } from './actions';
import { AccessTab } from './access';
import { useUsers, type User } from './data';
import { EventEntry, isActivity } from './events';
import { useFormat } from './format';
import { Act, Avatar, Entry, LoadingRows, Page, Section, Sections, tabListClass, useTrail } from './parts';
import { statusTone } from './users';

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
  const trail = useTrail(t('users'), toUsers, user?.name);

  return (
    <Page
      back={{ label: t('backToUsers'), onBack: toUsers }}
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
            <Button variant="secondary" onClick={toUsers}>
              {t('backToUsers')}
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
        onDone={(done) => done === 'delete' && toUsers()}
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
        <Button
          variant={user.status === 'locked' || user.status === 'inactive' ? 'primary' : 'secondary'}
          onClick={() => onAction(main)}
        >
          {t(`action.${actionKey(main, user)}`)}
        </Button>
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
        <Tabs.List
          aria-label={t('user')}
          className={tabListClass}
        >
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
      return t('reason.invited');
    case 'inactive':
      return since('account.deactivated');
    case 'active':
      return user.lastSignIn
        ? t('reason.active', { when: format.ago(user.lastSignIn) })
        : t('reason.neverSignedIn');
  }
}

function DetailsTab({ user }: { user: User }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const format = useFormat();
  const activity = user.events.filter(isActivity);
  const created = user.events.find(({ action }) => action === 'account.created');

  return (
    <Sections>
      <Section
        action={
          <Act
            variant="ghost"
            onClick={() => void navigate({ to: '/events', search: { user: user.id } })}
          >
            {t('allEvents')}
          </Act>
        }
        empty={activity.length === 0 && t('noActivity')}
        title={t('recentActivity')}
      >
        {activity.slice(0, 5).map((entry) => (
          <EventEntry entry={entry} key={entry.id} />
        ))}
      </Section>
      <Section title={t('userDetails')}>
        <Entry detail={user.email} fact icon={Mail} title={t('email')} />
        <Entry detail={user.name} fact icon={UserRound} title={t('userName')} />
        {created ? (
          <Entry detail={format.day(created.recordedAt)} fact icon={CalendarPlus} title={t('added')} />
        ) : null}
      </Section>
    </Sections>
  );
}

function CredentialsTab({ onAction, user }: { onAction: (action: UserAction) => void; user: User }) {
  const { t } = useTranslation();
  const format = useFormat();
  const available = actionsFor(user);

  return (
    <Sections>
      <Section title={t('signInMethods')}>
        <Entry
          action={
            available.includes('reset-password') ? (
              <Act onClick={() => onAction('reset-password')}>
                {t(user.status === 'invited' ? 'sendAgain' : 'reset')}
              </Act>
            ) : undefined
          }
          detail={
            user.passwordSetAt
              ? t('password.set', { when: format.day(user.passwordSetAt) })
              : t('password.unset')
          }
          icon={KeyRound}
          title={t('password.title')}
        />
        <Entry
          action={
            available.includes('reset-mfa') ? (
              <Act onClick={() => onAction('reset-mfa')}>{t('reset')}</Act>
            ) : undefined
          }
          detail={t(user.mfa ? 'mfa.app' : 'mfa.none')}
          icon={ShieldCheck}
          title="MFA"
        />
      </Section>
      {available.includes('revoke-sessions') ? (
        <Section title={t('sessions.title')}>
          <Entry
            action={<Act onClick={() => onAction('revoke-sessions')}>{t('sessions.end')}</Act>}
            detail={t('sessions.description')}
            icon={LogOut}
            title={t('sessions.all')}
          />
        </Section>
      ) : null}
    </Sections>
  );
}
