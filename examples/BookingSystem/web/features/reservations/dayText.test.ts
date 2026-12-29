// @vitest-environment jsdom
import { parseDate } from '@internationalized/date';
import { cleanup, renderHook } from '@testing-library/react';
import { createElement, type ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { afterEach, describe, expect, it } from 'vitest';

import { createI18n } from '../../shared/i18n';
import { passedMoment, useDayText } from './dayText';

afterEach(cleanup);

it('writes the year of a period when it is not of this year or the next', async () => {
  const i18n = createI18n([]);
  await i18n.changeLanguage('en');
  const { result } = renderHook(() => useDayText(parseDate('2026-12-27')), {
    wrapper: ({ children }: { children: ReactNode }) => createElement(I18nextProvider, { i18n }, children),
  });
  const range = (first: string, last: string) =>
    result.current.range(parseDate(first), parseDate(last)).replace(/\s/g, ' ');

  expect(range('2026-01-05', '2026-01-08')).not.toContain('20');
  expect(range('2027-01-05', '2027-01-08')).not.toContain('20');
  expect(range('2025-01-05', '2025-01-08')).toContain('2025');
  expect(range('2028-01-05', '2028-01-08')).toContain('2028');
});

describe('the moment at which a time ran out', () => {
  const at = (moment: string, now: string, zone = 'Europe/Warsaw') => {
    const { day, time } = passedMoment(Date.parse(moment), Date.parse(now), 'en-GB', zone);

    return day === undefined ? time : `${day.replace(/\u00a0/g, ' ')}, ${time}`;
  };
  const now = '2026-12-29T10:30:00Z';

  it.each([
    ['of today, the time alone', '2026-12-29T08:15:00Z', '09:15'],
    ['of yesterday, with the day', '2026-12-28T20:28:00Z', '28 Dec, 21:28'],
    ['of an earlier year, with the year', '2025-12-26T20:28:00Z', '26 Dec 2025, 21:28'],
  ])('%s', (_, moment, words) => {
    expect(at(moment, now)).toBe(words);
  });

  it('has the day from the first minute after midnight', () => {
    // Midnight in Warsaw is 23:00 UTC.
    const before = '2026-12-28T22:59:00Z';

    expect(at(before, before)).toBe('23:59');
    expect(at(before, '2026-12-28T23:01:00Z')).toBe('28 Dec, 23:59');
    expect(at('2026-12-28T23:01:00Z', '2026-12-28T23:02:00Z')).toBe('00:01');
  });

  it('counts the days of the clock of the user, not those of UTC', () => {
    // One day in UTC, two days in Warsaw.
    expect(at('2026-12-28T22:30:00Z', '2026-12-28T23:30:00Z')).toBe('28 Dec, 23:30');
    // Two days in UTC, one day in New York.
    expect(at('2026-12-28T23:30:00Z', '2026-12-29T01:00:00Z', 'America/New_York')).toBe('18:30');
  });
});
