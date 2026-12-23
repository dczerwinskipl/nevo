import {
  Badge,
  Button,
  EmptyState,
  Icon,
  InformationList,
  InputGroup,
  MenuItem,
  OverflowMenu,
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
  TextInput,
  Typography,
  cn,
  type StatusTone,
} from '@nevo/ui';
import { Link, useNavigate } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { actionKey, actionsFor, UserActionDialog, type UserAction } from './actions';
import { useAccessOf, useRoles, useUsers, type Status, type User } from './data';
import { AddUserDialog } from './forms';
import { useFormat } from './format';
import { Avatar, LoadingRows, Page } from './parts';

export const statusTone: Record<Status, StatusTone> = {
  active: 'success',
  locked: 'attention',
  invited: 'info',
  inactive: 'neutral',
};

/** Only people who sign in: an invitation or an inactive account has nothing to protect yet. */
const signsIn = ({ status }: User) => status === 'active' || status === 'locked';
const filters = {
  all: () => true,
  locked: (user: User) => user.status === 'locked',
  noMfa: (user: User) => signsIn(user) && !user.mfa,
  invited: (user: User) => user.status === 'invited',
  inactive: (user: User) => user.status === 'inactive',
};
type Filter = keyof typeof filters;

const columns =
  '@min-[48rem]/page:grid-cols-[minmax(0,1fr)_9rem_8.5rem_5rem_7rem] @min-[48rem]/page:items-center';
const wideOnly = 'hidden @min-[48rem]/page:block';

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
        actions: error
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

function UserList({ users }: { users: User[] }) {
  const { t } = useTranslation();
  const [filter, setFilter] = useState<Filter>('all');
  const [query, setQuery] = useState('');
  const [asked, setAsked] = useState<{ action: UserAction; user: User }>();
  const roles = useRoleNames(users);
  const wanted = query.trim().toLocaleLowerCase();
  const shown = users.filter(
    (user) =>
      filters[filter](user) &&
      (user.name.toLocaleLowerCase().includes(wanted) ||
        user.email.toLocaleLowerCase().includes(wanted)),
  );
  const clear = () => {
    setFilter('all');
    setQuery('');
  };

  return (
    <div className="grid min-w-0 grid-cols-1 gap-5">
      <div className="flex flex-col gap-3 @min-[48rem]/page:flex-row @min-[48rem]/page:items-center">
        <div className="w-full @min-[48rem]/page:max-w-90">
          <InputGroup>
            <InputGroup.Addon>
              <Icon name="search" size="sm" />
            </InputGroup.Addon>
            <TextInput
              aria-label={t('search.label')}
              placeholder={t('search.placeholder')}
              value={query}
              onChange={(event) => setQuery(event.target.value)}
            />
          </InputGroup>
        </div>
        <div className="@min-[48rem]/page:w-48">
          <Select value={filter} onValueChange={(value) => setFilter(value as Filter)}>
            <SelectTrigger aria-label={t('filter.label')}>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {(Object.keys(filters) as Filter[]).map((key) => (
                <SelectItem key={key} value={key}>
                  {`${t(`filter.${key}`)} (${users.filter(filters[key]).length})`}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
      </div>
      {shown.length === 0 ? (
        <EmptyState
          actions={
            <Button variant="secondary" onClick={clear}>
              {t('search.clear')}
            </Button>
          }
          description={t('search.emptyHint')}
          icon="search"
          title={t('search.empty')}
          variant="pane"
        />
      ) : (
        // Rows keep their hover inset, their text starts on the edge of the header and the search field.
        <div className="-mx-2 grid min-w-0 grid-cols-1 gap-1">
          <div className="flex gap-3 px-2 @max-[48rem]/page:hidden">
            <Typography
              as="div"
              className={cn('grid min-w-0 flex-1 gap-x-5 text-content-secondary', columns)}
              variant="label-sm"
            >
              <span>{t('user')}</span>
              <span>{t('role_one')}</span>
              <span>{t('lastSignIn')}</span>
              <span>MFA</span>
              <span>{t('accountStatus')}</span>
            </Typography>
            <span className="w-control-height-compact shrink-0" />
          </div>
          <InformationList>
            {shown.map((user) => (
              <UserRow
                key={user.id}
                roles={roles.get(user.id)}
                user={user}
                onAction={(action) => setAsked({ action, user })}
              />
            ))}
          </InformationList>
        </div>
      )}
      <UserActionDialog {...asked} onClose={() => setAsked(undefined)} />
    </div>
  );
}

function useRoleNames(users: User[]): ReadonlyMap<string, string[]> {
  const format = useFormat();
  const roles = useRoles();
  const access = useAccessOf(users.map(({ id }) => id));
  const names = new Map(roles.data?.map((role) => [role.roleId, format.role(role)]));

  return new Map(
    [...access].map(([id, { assignments }]) => [
      id,
      [...new Set(assignments.map(({ roleId }) => names.get(roleId) ?? roleId))],
    ]),
  );
}

function UserRow({
  onAction,
  roles,
  user,
}: {
  onAction: (action: UserAction) => void;
  roles?: string[];
  user: User;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const quiet = cn('truncate text-content-secondary', wideOnly);

  return (
    <InformationList.Item className="py-2.5" interactive>
      <InformationList.Content>
        <div className={cn('grid min-w-0 grid-cols-1 gap-x-5 gap-y-1.5', columns)}>
          <div className="flex min-w-0 items-center gap-3">
            <Avatar name={user.name} />
            <div className="grid min-w-0 flex-1 grid-cols-1 gap-0.5">
              <Typography as="h2" className="truncate" variant="title-sm">
                {/* The whole row opens the user; the menu lies above this link. Row content takes no clicks by itself. */}
                <Link
                  className="pointer-events-auto outline-none after:absolute after:inset-0 after:rounded-control focus-visible:after:outline-2 focus-visible:after:outline-focus-ring"
                  params={{ userId: user.id }}
                  to="/users/$userId"
                >
                  {user.name}
                </Link>
              </Typography>
              <Typography className="truncate text-content-secondary" variant="body-sm">
                {user.email}
              </Typography>
            </div>
          </div>
          <Typography as="div" className={cn('truncate', wideOnly)} variant="body-sm">
            {roles?.[0] ?? <span className="text-content-secondary">–</span>}
            {roles && roles.length > 1 ? (
              <span className="text-content-secondary"> +{roles.length - 1}</span>
            ) : null}
          </Typography>
          <Typography as="div" className={quiet} variant="body-sm">
            {user.lastSignIn ? format.ago(user.lastSignIn) : t('time.never')}
          </Typography>
          <Typography as="div" className={quiet} variant="body-sm">
            {user.mfa ? (
              t('mfa.on')
            ) : signsIn(user) ? (
              <span className="text-status-attention">{t('mfa.off')}</span>
            ) : (
              '–'
            )}
          </Typography>
          {/* The normal status is quiet text; narrow rows leave it out. */}
          {user.status === 'active' ? (
            <Typography as="div" className={quiet} variant="body-sm">
              {t('status.active')}
            </Typography>
          ) : (
            <Badge className="ml-12 @min-[48rem]/page:ml-0" tone={statusTone[user.status]}>
              {t(`status.${user.status}`)}
            </Badge>
          )}
        </div>
      </InformationList.Content>
      <InformationList.Trailing className="relative z-10 self-center">
        <OverflowMenu label={user.name} size="sm" triggerLabel={t('actionsOf', { name: user.name })}>
          {actionsFor(user)
            .filter((action) => action !== 'delete')
            .map((action) => (
              <MenuItem key={action} onSelect={() => onAction(action)}>
                {t(`action.${actionKey(action, user)}`)}
              </MenuItem>
            ))}
        </OverflowMenu>
      </InformationList.Trailing>
    </InformationList.Item>
  );
}
