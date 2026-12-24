import {
  Button,
  cn,
  EmptyState,
  Icon,
  InformationList,
  InputGroup,
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
  TextInput,
  Typography,
} from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { LoadingRows, Page } from '../../shared/Page';
import { AddUserDialog } from './AddUserDialog';
import { UserActionDialog } from './UserActionDialog';
import { columns, useRoleNames, UserRow } from './UserRow';
import type { UserAction } from './actions';
import { type User, useUsers } from './data';
import { type Filter, filters } from './status';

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
      (user.name.toLocaleLowerCase().includes(wanted) || user.email.toLocaleLowerCase().includes(wanted)),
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
