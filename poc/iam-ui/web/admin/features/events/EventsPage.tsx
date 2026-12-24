import {
  BreadcrumbItem,
  Breadcrumbs,
  Button,
  cn,
  EmptyState,
  Icon,
  InputGroup,
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
  TextInput,
  Typography,
  useWorkspaceCapabilities,
} from '@nevo/ui';
import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { ScrollText } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { LoadingRows, Page } from '../../shared/Page';
import { useFormat } from '../../shared/format';
import { useBack } from '../../shared/useBack';
import { useKept } from '../../shared/useKept';
import { HappeningRow, subjectOf } from './HappeningRow';
import { useEvents } from './data';
import { groupEvents, HOUR } from './grouping';
import { useAbout, useNames } from './names';
import { isActivity, type Kind, kinds } from './rules';

const PAGE = 50;

const DAY = 24 * HOUR;

const periods = { week: 7 * DAY, month: 30 * DAY, all: Infinity };

type Period = keyof typeof periods;

const route = getRouteApi('/events');

export function EventsPage() {
  const { user } = route.useSearch();

  // The events of one user are a page of their own, with their own filters.
  return <Events key={user} user={user} />;
}

function Events({ user }: { user?: string }) {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const events = useEvents();
  const names = useNames();
  const about = useAbout();
  const [limit, setLimit] = useKept('limit', PAGE);
  const [query, setQuery] = useKept('query', '');
  const [kind, setKind] = useKept<Kind>('kind', 'all');
  const [period, setPeriod] = useKept<Period>('period', 'week');
  const [opened] = useState(Date.now);
  const { supportsSplit } = useWorkspaceCapabilities();
  const toUser = () => {
    if (user) {
      void navigate({ to: '/users/$userId', params: { userId: user } });
    }
  };
  const back = useBack(user ? names.user(user) : '', toUser);
  const activity = useMemo(() => (events.data ?? []).filter(isActivity), [events.data]);
  const wanted = query.trim().toLocaleLowerCase();
  const rows = groupEvents(
    activity.filter(
      (entry) =>
        (!user || entry.target === `user:${user}`) &&
        kinds[kind].test(entry.action) &&
        opened - Date.parse(entry.recordedAt) < periods[period],
    ),
    about,
  ).filter(({ entry }) => {
    const { name, userId } = subjectOf(entry, names);

    // An id is pasted, whole or its visible start; fewer characters are a part of a name.
    return name.toLocaleLowerCase().includes(wanted) || (wanted.length >= 8 && userId?.startsWith(wanted));
  });
  const days = Map.groupBy(rows.slice(0, limit), ({ entry }) => format.dayHeading(entry.recordedAt));

  return (
    <Page
      back={user ? back : undefined}
      error={events.error}
      header={{
        icon: ScrollText,
        // As on the page of the user: wide screens name the way back in the trail.
        identityContent:
          user && supportsSplit ? (
            <Breadcrumbs label={t('location')}>
              <BreadcrumbItem onPress={() => void navigate({ to: '/users' })}>{t('users')}</BreadcrumbItem>
              <BreadcrumbItem onPress={toUser}>{names.user(user)}</BreadcrumbItem>
              <BreadcrumbItem current>{t('events')}</BreadcrumbItem>
            </Breadcrumbs>
          ) : undefined,
        title: user ? t('eventsOf', { name: names.user(user) }) : t('events'),
      }}
      onRetry={events.refetch}
    >
      {events.isPending || names.pending ? (
        <LoadingRows rows={8} />
      ) : (
        <div className="grid grid-cols-1 gap-5">
          <div
            className={cn(
              'grid grid-cols-1 gap-3 @min-[20rem]/page:grid-cols-2',
              user
                ? '@min-[48rem]/page:grid-cols-[13rem_10rem]'
                : '@min-[48rem]/page:grid-cols-[minmax(0,22.5rem)_13rem_10rem]',
            )}
          >
            {user ? null : (
              <div className="@min-[20rem]/page:col-span-2 @min-[48rem]/page:col-span-1">
                <InputGroup>
                  <InputGroup.Addon>
                    <Icon name="search" size="sm" />
                  </InputGroup.Addon>
                  <TextInput
                    aria-label={t('searchEvents')}
                    placeholder={t('searchEvents')}
                    value={query}
                    onChange={(event) => setQuery(event.target.value)}
                  />
                </InputGroup>
              </div>
            )}
            <Filter keys={kinds} label={t('type')} name="kind" value={kind} onChange={setKind} />
            <Filter
              keys={periods}
              label={t('periodLabel')}
              name="period"
              value={period}
              onChange={setPeriod}
            />
          </div>
          {rows.length === 0 ? (
            <EmptyState
              description={t('search.emptyHint')}
              icon={ScrollText}
              title={t('noEvents')}
              variant="pane"
            />
          ) : (
            <div className="grid grid-cols-1 gap-7">
              {[...days].map(([day, items]) => (
                <section className="grid grid-cols-1 gap-1" key={day}>
                  <Typography as="h2" variant="title-md">
                    {day}
                  </Typography>
                  <ul className="m-0 list-none divide-y divide-border-subtle p-0">
                    {items.map((item) => (
                      <HappeningRow
                        item={item}
                        key={item.entry.id}
                        subject={user ? undefined : subjectOf(item.entry, names)}
                      />
                    ))}
                  </ul>
                </section>
              ))}
            </div>
          )}
          {rows.length > limit ? (
            <Button
              className="justify-self-center"
              variant="secondary"
              onClick={() => setLimit(limit + PAGE)}
            >
              {t('showMore')}
            </Button>
          ) : null}
        </div>
      )}
    </Page>
  );
}

function Filter<Key extends string>({
  keys,
  label,
  name,
  onChange,
  value,
}: {
  keys: Record<Key, unknown>;
  label: string;
  name: string;
  onChange: (key: Key) => void;
  value: Key;
}) {
  const { t } = useTranslation();

  return (
    <Select value={value} onValueChange={(next) => onChange(next as Key)}>
      <SelectTrigger aria-label={label}>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        {Object.keys(keys).map((key) => (
          <SelectItem key={key} value={key}>
            {t(`${name}.${key}`)}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  );
}
