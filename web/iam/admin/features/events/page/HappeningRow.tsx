import { cn, Icon, Typography } from '@nevo/ui';
import { Link } from '@tanstack/react-router';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { AppTile, Avatar } from '../../../shared/Avatar';
import { named, useFormat } from '../../../shared/format';
import { When } from '../../../shared/page/Section';
import { ShortId } from '../../../shared/ShortId';
import { iconOf } from '../icons';
import { lockedOut, problem, routine } from '../rules';
import type { Happening } from './grouping';
import type { Subject } from './subject';

export function HappeningRow({
  item: { about, count, entry, since },
  subject,
}: {
  item: Happening;
  /** Left out on a page about one user. */
  subject?: Subject;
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
