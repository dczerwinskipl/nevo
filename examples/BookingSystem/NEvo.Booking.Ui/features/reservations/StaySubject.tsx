import { getLocalTimeZone, parseDate, today } from '@internationalized/date';
import { useTranslation } from 'react-i18next';

import { useDayText } from './dayText';

/** The room and the days of a reservation, for the message about an action that failed after its panel was left. */
export function StaySubject({ room, start, end }: { room: string | null; start: string; end: string }) {
  const { t } = useTranslation();
  const day = useDayText(today(getLocalTimeZone()));

  return `${room ?? t('reservations.noName')}, ${day.range(parseDate(start), parseDate(end))}`;
}
