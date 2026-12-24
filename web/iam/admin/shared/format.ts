import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';

import type { Scope } from './api/scope';

const DAY = 86_400_000;

const startOfDay = (time: Date) => new Date(time).setHours(0, 0, 0, 0);

const daysAgo = (time: Date) => Math.round((startOfDay(new Date()) - startOfDay(time)) / DAY);

/** Texts for dates and for the names that come from the API. */
export function useFormat() {
  const { t, i18n } = useTranslation();
  const locale = i18n.language;
  const date = (time: Date) =>
    time.toLocaleDateString(locale, {
      day: 'numeric',
      month: 'long',
      year: time.getFullYear() === new Date().getFullYear() ? undefined : 'numeric',
    });
  const clock = (time: Date) => time.toLocaleTimeString(locale, { hour: 'numeric', minute: '2-digit' });
  const relative = (value: number, unit: 'minute' | 'hour' | 'day') =>
    new Intl.RelativeTimeFormat(locale, { numeric: 'auto', style: 'short' }).format(value, unit);

  return {
    /** How long ago: "12 min temu", "wczoraj", "14 grudnia". */
    ago(iso: string) {
      const time = new Date(iso);
      const minutes = Math.floor((Date.now() - time.getTime()) / 60_000);
      const days = daysAgo(time);
      if (minutes < 1) return t('time.now');
      if (minutes < 60) return relative(-minutes, 'minute');
      if (days === 0) return relative(-Math.floor(minutes / 60), 'hour');

      return days < 7 ? relative(-days, 'day') : date(time);
    },
    /** When exactly: "dziś, 9:42", "wczoraj, 16:20", "14 grudnia, 8:05". */
    at(iso: string) {
      const time = new Date(iso);
      const days = daysAgo(time);

      return `${days < 2 ? relative(-days, 'day') : date(time)}, ${clock(time)}`;
    },
    day: (iso: string) => date(new Date(iso)),
    clock: (iso: string) => clock(new Date(iso)),
    /** The heading of a day: "Dzisiaj", "Wczoraj", "14 grudnia". */
    dayHeading(iso: string) {
      const time = new Date(iso);
      const days = daysAgo(time);
      const text = days < 2 ? relative(-days, 'day') : date(time);

      return text.charAt(0).toLocaleUpperCase(locale) + text.slice(1);
    },
    /** An id stays as it is: the catalog does not have it, or the user may not see it. */
    role: (role: { roleId: string; displayName: string } | string) =>
      typeof role === 'string' ? role : named(t, 'role', role.roleId, role.displayName),
    permission: (item: { permission: string; displayName: string } | string) =>
      typeof item === 'string' ? item : named(t, 'permission', item.permission, item.displayName),
    scope: ({ dimensions }: Scope) =>
      Object.entries(dimensions).map(([id, { unrestricted, values }]) => ({
        name: named(t, 'dimension', id, id),
        values: unrestricted ? t('scope.all') : (values ?? []).join(', '),
      })),
    dimension: (id: string) => named(t, 'dimension', id, id),
  };
}

/** IAM's own names are English; those of an application are used as they are. */
export const named = (t: TFunction, kind: string, id: string, fallback: string) =>
  t(`${kind}.${id.replace(/[.-]/g, '_')}`, { defaultValue: fallback });
