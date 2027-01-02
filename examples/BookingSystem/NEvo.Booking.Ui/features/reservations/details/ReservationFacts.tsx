import type { CalendarDate } from '@internationalized/date';
import { DescriptionList } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { localeOf } from '../../../shared/i18n';
import { useDayText } from '../dayText';
import { leftText } from '../read-model';

/** How long there is to confirm, and the days of the stay. */
export function ReservationFacts({
  arrival,
  departure,
  today,
  deadline,
}: {
  arrival: CalendarDate;
  departure: CalendarDate;
  today: CalendarDate;
  /** Only while the time runs. */
  deadline?: { confirmBy: number; left: number };
}) {
  const { t, i18n } = useTranslation();
  const dayText = useDayText(today);
  const time = deadline
    ? new Intl.DateTimeFormat(localeOf(i18n.language), { timeStyle: 'short' }).format(deadline.confirmBy)
    : undefined;
  const facts: readonly (readonly [string, string])[] = [
    [t('reservations.arrival'), dayText.long(arrival)],
    [t('reservations.departure'), dayText.long(departure)],
    [t('reservations.nightsLabel'), String(departure.compare(arrival))],
  ];

  return (
    <DescriptionList>
      {deadline ? (
        <DescriptionList.Item>
          <DescriptionList.Term>{t('reservation.timeToConfirm')}</DescriptionList.Term>
          <DescriptionList.Detail emphasis="primary">
            {/* A screen reader gets until when, which stays the same while the seconds run. */}
            <span aria-hidden className="tabular-nums">
              <span className="text-status-attention">{leftText(deadline.left)}</span>{' '}
              {t('reservation.until', { time })}
            </span>
            <span className="sr-only">{t('reservations.timeUntil', { time })}</span>
            <span className="block text-content-secondary">{t('reservation.freeAfterwards')}</span>
          </DescriptionList.Detail>
        </DescriptionList.Item>
      ) : null}
      {facts.map(([term, detail]) => (
        <DescriptionList.Item key={term}>
          <DescriptionList.Term>{term}</DescriptionList.Term>
          <DescriptionList.Detail emphasis="primary">{detail}</DescriptionList.Detail>
        </DescriptionList.Item>
      ))}
    </DescriptionList>
  );
}
