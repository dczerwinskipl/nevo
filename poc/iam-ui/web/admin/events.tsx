import {
  BreadcrumbItem,
  Breadcrumbs,
  Button,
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
  cn,
  useWorkspaceCapabilities,
  type IconGlyph,
} from '@nevo/ui';
import { getRouteApi, Link, useNavigate } from '@tanstack/react-router';
import {
  AppWindow,
  CircleAlert,
  KeyRound,
  KeySquare,
  Lock,
  LogIn,
  LogOut,
  ScrollText,
  Shield,
  ShieldAlert,
  ShieldCheck,
  UserRound,
} from 'lucide-react';
import { useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import type { AuditEntry } from './api';
import { subjectId, useAccounts, useClients, useEvents, usePermissions, useRoles } from './data';
import { named, useFormat } from './format';
import { applicationOfClient, signedInTo } from './made-up';
import { AppTile, Avatar, Entry, LoadingRows, Page, When } from './parts';

const PAGE = 50;
const HOUR = 3_600_000;
const DAY = 24 * HOUR;

/** Left out: steps inside another event, and what IAM does by itself when it starts. */
const noise =
  /^(iam\.(catalog|role-template|system-role|role\.created-from)|poc\.|example\.|authentication\.mfa-required|mfa\.enrollment-started)/;
export const isActivity = ({ action }: AuditEntry) => !noise.test(action);

const lockedOut = 'account.locked-out';
const refused = /^authentication\.(failed|rejected)/;
/** Routine is quiet, a change is said clearly, a problem has the colour. */
const routine = /^(authentication\.(succeeded|signed-out)|password\.reset-requested|mfa\.enrollment-authorized)/;
const problem = /locked-out|[.-](failed|rejected|denied|outcomeunknown)$/;

const icons: [RegExp, IconGlyph][] = [
  [/locked-out/, Lock],
  [refused, ShieldAlert],
  [/^operation/, CircleAlert],
  [/^authentication\.signed-out|sessions-revoked/, LogOut],
  [/^authentication/, LogIn],
  [/^mfa|mfa-reset/, ShieldCheck],
  [/password/, KeyRound],
  [/permission-granted|^iam\.permission/, KeySquare],
  [/role/, Shield],
  [/^client/, AppWindow],
  [/^account/, UserRound],
];
const iconOf = (action: string) => icons.find(([match]) => match.test(action))?.[1] ?? ScrollText;

const kinds = {
  all: /./,
  problems: problem,
  signIns: /^authentication\./,
  credentials: /^(password|mfa)\.|password-reset|mfa-reset/,
  access: /^iam\./,
  accounts: /^(account|client)\./,
};
type Kind = keyof typeof kinds;
const periods = { week: 7 * DAY, month: 30 * DAY, all: Infinity };
type Period = keyof typeof periods;

/** One event among the facts of one user. */
export function EventEntry({ entry }: { entry: AuditEntry }) {
  const { t } = useTranslation();
  const format = useFormat();
  const about = useAbout();

  return (
    <Entry
      action={<When>{format.at(entry.recordedAt)}</When>}
      attention={problem.test(entry.action)}
      detail={about(entry).join(', ')}
      icon={iconOf(entry.action)}
      title={named(t, 'event', entry.action, entry.action)}
    />
  );
}

/** The log names everything by id. */
function useNames() {
  const format = useFormat();
  const accounts = useAccounts();
  const clients = useClients();
  const permissions = usePermissions();
  const roles = useRoles();

  return {
    clients: clients.data ?? [],
    user: (id: string) => accounts.data?.find(({ accountId }) => accountId === id)?.userName ?? id,
    client: (id: string) => {
      const client = clients.data?.find(({ clientId }) => clientId === id);

      return client ? applicationOfClient(client) : id;
    },
    role: (id: string) => {
      const role = roles.data?.find(({ roleId }) => roleId === id);

      return role ? format.role(role) : id;
    },
    permission: (id: string) => {
      const permission = permissions.data?.find((item) => item.permission === id);

      return permission ? format.permission(permission) : id;
    },
  };
}

/** What is worth knowing about an event besides its name. */
function useAbout() {
  const { t } = useTranslation();
  const names = useNames();

  return (entry: AuditEntry): string[] => {
    const { actor, details, reasonCode, target } = entry;
    const application = signedInTo(entry, names.clients);

    return [
      application && applicationOfClient(application),
      details?.role && names.role(details.role),
      details?.permission && names.permission(details.permission),
      reasonCode && reasonCode !== 'mfa' && named(t, 'reasonCode', reasonCode, reasonCode),
      actor && target && `${actor.kind}:${actor.id}` !== target
        ? t('by', { name: actor.kind === 'user' ? names.user(actor.id) : t('system') })
        : undefined,
    ].filter((part): part is string => Boolean(part));
  };
}

interface Happening {
  entry: AuditEntry;
  about: string[];
  count: number;
  /** When the first of the repeated events was. */
  since: string;
}

/** The same thing again within an hour is one row, and so are a lock and the attempts that led to it. */
function together(entries: AuditEntry[], about: (entry: AuditEntry) => string[]): Happening[] {
  const rows: Happening[] = [];
  const last = new Map<string | null, Happening>();
  for (const entry of entries) {
    const row = last.get(entry.target);
    const text = about(entry);
    const near = row && Date.parse(row.since) - Date.parse(entry.recordedAt) < HOUR;
    const again =
      row?.entry.action === entry.action && row.about.join() === text.join() && entry.action !== lockedOut;
    const attempt = row?.entry.action === lockedOut && refused.test(entry.action);
    if (near && (again || attempt)) {
      row.count++;
      row.since = entry.recordedAt;
    } else if (near && entry.action === lockedOut && refused.test(row.entry.action)) {
      // The last attempt is in the log after the lock it caused.
      row.entry = { ...entry, recordedAt: row.entry.recordedAt };
    } else {
      const next = {
        entry,
        about: text,
        count: entry.action === lockedOut ? 0 : 1,
        since: entry.recordedAt,
      };
      rows.push(next);
      last.set(entry.target, next);
    }
  }

  return rows;
}

const route = getRouteApi('/events');

export function EventsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const { user } = route.useSearch();
  const events = useEvents();
  const names = useNames();
  const about = useAbout();
  const [limit, setLimit] = useState(PAGE);
  const [query, setQuery] = useState('');
  const [kind, setKind] = useState<Kind>('all');
  const [period, setPeriod] = useState<Period>('week');
  const [opened] = useState(Date.now);
  const { supportsSplit } = useWorkspaceCapabilities();
  const toUser = () => user && void navigate({ to: '/users/$userId', params: { userId: user } });
  const activity = useMemo(() => (events.data ?? []).filter(isActivity), [events.data]);
  const wanted = query.trim().toLocaleLowerCase();
  const rows = together(
    activity.filter(
      (entry) =>
        (!user || entry.target === `user:${user}`) &&
        kinds[kind].test(entry.action) &&
        opened - Date.parse(entry.recordedAt) < periods[period],
    ),
    about,
  ).filter(({ entry }) => subjectOf(entry, names).name.toLocaleLowerCase().includes(wanted));
  const days = Map.groupBy(rows.slice(0, limit), ({ entry }) => format.dayHeading(entry.recordedAt));

  return (
    <Page
      back={user ? { label: t('backToUser'), onBack: toUser } : undefined}
      error={events.error}
      header={{
        icon: ScrollText,
        // As on the page of the user: wide screens name the way back in the trail.
        identityContent:
          user && supportsSplit ? (
            <Breadcrumbs label={t('location')}>
              <BreadcrumbItem onPress={() => void navigate({ to: '/users' })}>
                {t('users')}
              </BreadcrumbItem>
              <BreadcrumbItem onPress={toUser}>{names.user(user)}</BreadcrumbItem>
              <BreadcrumbItem current>{t('events')}</BreadcrumbItem>
            </Breadcrumbs>
          ) : undefined,
        title: user ? t('eventsOf', { name: names.user(user) }) : t('events'),
      }}
      onRetry={events.refetch}
    >
      {events.isPending ? (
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
            <Filter keys={periods} label={t('periodLabel')} name="period" value={period} onChange={setPeriod} />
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
            <Button className="justify-self-center" variant="secondary" onClick={() => setLimit(limit + PAGE)}>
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

/** Whom or what an event is about: mostly a user, sometimes a role or an application. */
function subjectOf({ action, actor, target }: AuditEntry, names: ReturnType<typeof useNames>) {
  // A change that failed has no target yet: the log knows only who tried.
  const userId = subjectId(target ?? (actor && `${actor.kind}:${actor.id}`));
  const name = userId
    ? names.user(userId)
    : action.startsWith('client.')
      ? names.client(target ?? '')
      : action.startsWith('iam.role.')
        ? names.role(target ?? '')
        : (target ?? '');

  return { name, userId, icon: action.startsWith('client.') ? AppWindow : Shield };
}

function HappeningRow({
  item: { about, count, entry, since },
  subject,
}: {
  item: Happening;
  subject?: ReturnType<typeof subjectOf>;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const { action, recordedAt } = entry;
  const quiet = routine.test(action);
  const what = named(t, 'event', action, action);
  const detail =
    action === lockedOut
      ? count > 0
        ? t('attempts', { count, since: format.clock(since) })
        : ''
      : [...about, count > 1 ? t('times', { count }) : undefined].filter(Boolean).join(', ');

  return (
    <li className="flex min-w-0 items-center gap-3 py-2.5">
      {subject ? (
        subject.userId ? (
          <Avatar name={subject.name} />
        ) : (
          <AppTile icon={subject.icon} name={subject.name} />
        )
      ) : null}
      <div
        className={cn(
          'grid min-w-0 flex-1 grid-cols-1 gap-x-5 gap-y-0.5',
          subject &&
            '@min-[48rem]/page:grid-cols-[17rem_minmax(0,1fr)] @min-[48rem]/page:items-center',
        )}
      >
        {subject ? (
          <Typography
            as="h3"
            className="[overflow-wrap:anywhere] @min-[48rem]/page:truncate"
            variant={quiet ? 'body-md' : 'title-sm'}
          >
            <SubjectLink userId={subject.userId}>{subject.name}</SubjectLink>
          </Typography>
        ) : null}
        <div className="flex min-w-0 items-start gap-2.5">
          <span
            className={cn(
              'flex h-[1lh] shrink-0 items-center text-body-md',
              problem.test(action) ? 'text-status-attention' : 'text-content-secondary',
            )}
          >
            <Icon name={iconOf(action)} size="sm" />
          </span>
          <div className="min-w-0">
            <Typography
              as="div"
              className={cn(quiet && 'text-content-secondary')}
              variant={quiet ? 'body-md' : 'title-sm'}
            >
              {quiet && detail ? `${what}, ${detail}` : what}
            </Typography>
            {detail && !quiet ? (
              <Typography as="div" className="text-content-secondary" variant="body-sm">
                {detail}
              </Typography>
            ) : null}
          </div>
        </div>
      </div>
      <When>{format.clock(recordedAt)}</When>
    </li>
  );
}

const SubjectLink = ({ children, userId }: { children: ReactNode; userId?: string }) =>
  userId ? (
    <Link params={{ userId }} to="/users/$userId">
      {children}
    </Link>
  ) : (
    children
  );
