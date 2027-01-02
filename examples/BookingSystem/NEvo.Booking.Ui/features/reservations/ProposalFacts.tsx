import { parseDate, type CalendarDate } from '@internationalized/date';
import { DescriptionList, Typography } from '@nevo/ui';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { localeOf } from '../../shared/i18n';
import { useDayText } from './dayText';
import { leftText, type Reservation, type ReservationState } from './read-model';

export function ProposalFacts({
  row,
  state,
  today,
  children,
}: {
  row: Reservation;
  state: Extract<ReservationState, { kind: 'newDates' | 'unconfirmed' }>;
  today: CalendarDate;
  /** Further facts, in the same columns. */
  children?: ReactNode;
}) {
  const { t, i18n } = useTranslation();
  const day = useDayText(today);
  const describe = ({ start, end }: Pick<Reservation, 'start' | 'end'>) =>
    day.range(parseDate(start), parseDate(end)) +
    ', ' +
    t('reservations.nights', { count: parseDate(end).compare(parseDate(start)) });
  const time = new Intl.DateTimeFormat(localeOf(i18n.language), { timeStyle: 'short' }).format(state.confirmBy);
  const hint = t(row.status === 'Pending' ? 'dates.pending' : state.left ? 'dates.valid' : 'dates.still');
  const present = (
    <DescriptionList.Item>
      <DescriptionList.Term>{t('dates.present')}</DescriptionList.Term>
      <DescriptionList.Detail>
        {describe(row)}
        <span className="block text-content-secondary">{state.left ? t('dates.release') : hint}</span>
      </DescriptionList.Detail>
    </DescriptionList.Item>
  );
  return (
    <DescriptionList>
      {state.left ? (
        <DescriptionList.Item>
          <DescriptionList.Term>{t('reservation.timeToConfirm')}</DescriptionList.Term>
          <DescriptionList.Detail emphasis="primary">
            <span aria-hidden className="tabular-nums">
              <span className="text-status-attention">{leftText(state.left)}</span> {t('reservation.until', { time })}
            </span>
            <span className="sr-only">{t('reservations.timeUntil', { time })}</span>
            <span className="block text-content-secondary">{hint}</span>
          </DescriptionList.Detail>
        </DescriptionList.Item>
      ) : (
        present
      )}
      <DescriptionList.Item>
        <DescriptionList.Term>{t('dates.new')}</DescriptionList.Term>
        <DescriptionList.Detail>
          <Typography
            as="span"
            variant={state.left ? 'title-sm' : 'body-sm'}
            className={state.left ? 'text-content-primary' : 'text-content-secondary'}
          >
            {describe(row.proposal!)}
          </Typography>
        </DescriptionList.Detail>
      </DescriptionList.Item>
      {state.left ? present : null}
      {children}
    </DescriptionList>
  );
}
