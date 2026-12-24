import { cn, Icon, Typography } from '@nevo/ui';
import { Link } from '@tanstack/react-router';
import { AppWindow, Shield } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { AppTile, Avatar } from '../../shared/Avatar';
import { When } from '../../shared/Section';
import { ShortId } from '../../shared/ShortId';
import { named, useFormat } from '../../shared/format';
import { subjectId } from '../users/data';
import type { AuditEntry } from './api';
import type { Happening } from './grouping';
import { iconOf } from './icons';
import { useNames } from './names';
import { lockedOut, problem, routine } from './rules';

/** Whom or what an event is about: mostly a user, sometimes a role or an application. */
export function subjectOf({ action, actor, target }: AuditEntry, names: ReturnType<typeof useNames>) {
  // A change that failed has no target yet: the log knows only who tried.
  const userId = subjectId(target ?? (actor && `${actor.kind}:${actor.id}`));
  const userName = userId && names.userName(userId);
  const name = userId
    ? (userName ?? names.unnamed)
    : action.startsWith('client.')
      ? names.client(target ?? '')
      : action.startsWith('iam.role.')
        ? names.role(target ?? '')
        : (target ?? '');

  return {
    name,
    userId,
    /** There is a user to open; otherwise only the id says who it was. */
    opens: Boolean(userName),
    icon: action.startsWith('client.') ? AppWindow : Shield,
  };
}

export function HappeningRow({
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
          subject && '@min-[48rem]/page:grid-cols-[17rem_minmax(0,1fr)] @min-[48rem]/page:items-center',
        )}
      >
        {subject ? (
          <div className="flex min-w-0 flex-wrap items-baseline gap-x-2">
            <Typography
              as="h3"
              className="min-w-0 [overflow-wrap:anywhere] @min-[48rem]/page:truncate"
              variant={quiet ? 'body-md' : 'title-sm'}
            >
              <SubjectLink userId={subject.opens ? subject.userId : undefined}>{subject.name}</SubjectLink>
            </Typography>
            {subject.userId && !subject.opens ? <ShortId id={subject.userId} /> : null}
          </div>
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
