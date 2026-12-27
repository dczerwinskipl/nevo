import { CalendarDate } from '@internationalized/date';
import { describe, expect, it } from 'vitest';

import { firstArrival, nightsOf, stayOf } from './stayDays';

const day = (year: number, month: number, date: number) => new CalendarDate(year, month, date);
const FIRST = day(2026, 12, 28);

/** As text, so that a difference reads. */
const of = (search: object) => {
  const { arrival, departure, people } = stayOf(search, FIRST);

  return [arrival.toString(), departure.toString(), people];
};

describe('the first possible arrival', () => {
  it.each([
    ['the local calendar is ahead of UTC', day(2027, 1, 1), day(2026, 12, 31), '2027-01-02'],
    ['UTC is ahead of the local calendar', day(2026, 12, 31), day(2027, 1, 1), '2027-01-02'],
    ['both have the same day', day(2026, 12, 27), day(2026, 12, 27), '2026-12-28'],
  ])('is the later tomorrow when %s', (_, local, utc, first) => {
    expect(firstArrival(local, utc).toString()).toBe(first);
  });
});

describe('the stay of an address', () => {
  it('is one night from the first day for two people when the address says nothing', () => {
    expect(of({})).toEqual(['2026-12-28', '2026-12-29', 2]);
  });

  it('is what the address says', () => {
    expect(of({ arrival: '2027-01-05', departure: '2027-01-08', people: 4 })).toEqual(['2027-01-05', '2027-01-08', 4]);
  });

  it.each([
    ['the arrival is before the first day', '2026-12-27', '2026-12-30'],
    ['the departure is the arrival', '2027-01-05', '2027-01-05'],
    ['the departure is before the arrival', '2027-01-05', '2027-01-04'],
    ['a day does not exist', '2027-02-30', '2027-03-02'],
    ['a day is not a day', 'soon', '2027-03-02'],
  ])('is the first night, and says so, when %s', (_, arrival, departure) => {
    expect(of({ arrival, departure })).toEqual(['2026-12-28', '2026-12-29', 2]);
    expect(stayOf({ arrival, departure }, FIRST).unusable).toBe(true);
  });

  it('has nothing to say about an address without days or with days that can be reserved', () => {
    expect(stayOf({ people: 3 }, FIRST).unusable).toBe(false);
    expect(stayOf({ arrival: '2026-12-28', departure: '2026-12-29' }, FIRST).unusable).toBe(false);
  });

  it.each([
    [0, 2],
    [-1, 2],
    [1.5, 2],
    ['3', 2],
    [1000, 99],
  ])('takes %s people as %s', (people, taken) => {
    expect(of({ people })[2]).toBe(taken);
  });
});

it('counts the nights across months and years, the last day not among them', () => {
  expect(nightsOf({ arrival: day(2027, 3, 1), departure: day(2027, 3, 5) })).toBe(4);
  expect(nightsOf({ arrival: day(2026, 12, 30), departure: day(2027, 1, 2) })).toBe(3);
});
