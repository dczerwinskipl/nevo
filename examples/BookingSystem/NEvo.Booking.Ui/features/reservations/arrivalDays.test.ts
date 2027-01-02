import { CalendarDate } from '@internationalized/date';
import { describe, expect, it } from 'vitest';

import { firstArrival } from './arrivalDays';

const day = (year: number, month: number, date: number) => new CalendarDate(year, month, date);

describe('the first possible arrival', () => {
  it.each([
    ['the local calendar is ahead of UTC', day(2027, 1, 1), day(2026, 12, 31), '2027-01-02'],
    ['UTC is ahead of the local calendar', day(2026, 12, 31), day(2027, 1, 1), '2027-01-02'],
    ['both have the same day', day(2026, 12, 27), day(2026, 12, 27), '2026-12-28'],
  ])('is the later tomorrow when %s', (_, local, utc, first) => {
    expect(firstArrival(local, utc).toString()).toBe(first);
  });
});
