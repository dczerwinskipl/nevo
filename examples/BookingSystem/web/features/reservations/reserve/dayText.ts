import type { CalendarDate } from '@internationalized/date';
import { useTranslation } from 'react-i18next';

/** A day in words, short as in a heading ("tomorrow 27 Dec") and long as in the facts of the summary. */
export function useDayText(today: CalendarDate) {
  const { t, i18n } = useTranslation();
  const locale = i18n.language === 'pl' ? 'pl' : 'en-GB';
  const format = (day: CalendarDate, options: Intl.DateTimeFormatOptions) =>
    new Intl.DateTimeFormat(locale, { ...options, timeZone: 'UTC' }).format(day.toDate('UTC'));
  const near = (day: CalendarDate) =>
    day.compare(today) === 0 ? t('days.today') : day.compare(today) === 1 ? t('days.tomorrow') : undefined;

  return {
    short: (day: CalendarDate) => {
      const word = near(day);
      const date = format(day, { day: 'numeric', month: 'short' });
      const weekday = format(day, { weekday: 'short' }).replace('.', '');

      return `${word ?? weekday} ${date}`;
    },
    long: (day: CalendarDate) => {
      const word = near(day) ?? format(day, { weekday: 'long' });

      return `${word}, ${format(day, { day: 'numeric', month: 'long' })}`;
    },
  };
}
