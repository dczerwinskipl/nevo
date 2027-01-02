import { fromAbsolute, getLocalTimeZone, toCalendarDate, type CalendarDate } from '@internationalized/date';
import { useTranslation } from 'react-i18next';

/**
 * A moment that has passed, by the clock of the user: its time of day, and its day when that was not today. A day of an
 * earlier year has the year.
 */
export function passedMoment(moment: number, now: number, locale: string, timeZone = getLocalTimeZone()) {
  const dayOf = (at: number) => toCalendarDate(fromAbsolute(at, timeZone));
  const day = dayOf(moment);
  const today = dayOf(now);
  const time = new Intl.DateTimeFormat(locale, { timeStyle: 'short', timeZone }).format(moment);
  const year = day.year < today.year ? 'numeric' : undefined;

  return {
    time,
    day:
      day.compare(today) === 0
        ? undefined
        : new Intl.DateTimeFormat(locale, { day: 'numeric', month: 'short', year, timeZone: 'UTC' }).format(
            day.toDate('UTC'),
          )
          // A narrow column breaks around the date, not inside it.
          .replace(/ /g, '\u00a0'),
  };
}

/**
 * Days in words: short as in a heading ("tomorrow 27 Dec"), long as in the facts of the summary, and without the day of
 * the week as in a period ("9–12 Jan").
 */
export function useDayText(today: CalendarDate) {
  const { t, i18n } = useTranslation();
  const locale = i18n.language === 'pl' ? 'pl' : 'en-GB';
  const formatter = (options: Intl.DateTimeFormatOptions) =>
    new Intl.DateTimeFormat(locale, { ...options, timeZone: 'UTC' });
  const format = (day: CalendarDate, options: Intl.DateTimeFormatOptions) => formatter(options).format(day.toDate('UTC'));
  const near = (day: CalendarDate) =>
    day.compare(today) === 0 ? t('days.today') : day.compare(today) === 1 ? t('days.tomorrow') : undefined;

  return {
    short: (day: CalendarDate, withYear = false) => {
      const word = near(day);
      const date = format(day, { day: 'numeric', month: 'short', year: withYear ? 'numeric' : undefined });
      const weekday = format(day, { weekday: 'short' }).replace('.', '');

      return `${word ?? weekday} ${date}`;
    },
    long: (day: CalendarDate) => {
      const word = near(day) ?? format(day, { weekday: 'long' });

      const far = day.year < today.year || day.year > today.year + 1;

      return `${word}, ${format(day, { day: 'numeric', month: 'long', year: far ? 'numeric' : undefined })}`;
    },
    date: (day: CalendarDate) => format(day, { day: 'numeric', month: 'short' }),
    /** With the year when a day is not of this one or the next. */
    range: (first: CalendarDate, last: CalendarDate) => {
      const far = [first, last].some((day) => day.year < today.year || day.year > today.year + 1);

      return formatter({ day: 'numeric', month: 'short', year: far ? 'numeric' : undefined }).formatRange(
        first.toDate('UTC'),
        last.toDate('UTC'),
      );
    },
  };
}
