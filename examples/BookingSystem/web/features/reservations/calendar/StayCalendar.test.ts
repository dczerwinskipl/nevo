// @vitest-environment jsdom
import { CalendarDate } from '@internationalized/date';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { createElement as h, StrictMode, useState } from 'react';
import { afterEach, expect, it, vi } from 'vitest';

import type { StayDays } from './choiceOf';
import { StayCalendar } from './StayCalendar';

vi.mock('@nevo/ui', async (original) => ({
  ...(await original<typeof import('@nevo/ui')>()),
  useWorkspaceCapabilities: () => ({ supportsSplit: true }),
}));

afterEach(cleanup);

/** A day of 2099: far enough ahead, and 5 January is a Monday. */
const day = (month: number, date: number) => new CalendarDate(2099, month, date);
const text = ({ arrival, departure }: StayDays) => `${arrival} ${departure}`;

/** The calendar with its chosen days kept outside, as a screen has it. */
function open(today = day(1, 5), arrival = today.add({ days: 1 })) {
  const chosen: string[] = [];
  let waiting: string | null = null;

  function Holder() {
    const [value, setValue] = useState<StayDays>({ arrival, departure: arrival.add({ days: 2 }) });

    return h(StayCalendar, {
      value,
      today,
      firstDay: today.add({ days: 1 }),
      locale: 'en-GB',
      labels: { calendar: 'Days', earlier: 'Earlier', later: 'Later', today: 'today' },
      onChange: (next) => {
        chosen.push(text(next));
        setValue(next);
      },
      onPending: (next) => {
        waiting = next?.toString() ?? null;
      },
    });
  }

  render(h(StrictMode, null, h(Holder)));

  return { chosen, waiting: () => waiting };
}

const cell = (label: string) =>
  [...document.querySelectorAll<HTMLElement>('[role=gridcell] [role=button]')].find((one) =>
    new RegExp(`(^|, )\\w+day, ${label} 2099($| selected|, First)`).test(one.getAttribute('aria-label')!),
  )!;
const click = (label: string) => act(async () => void fireEvent.click(cell(label)));
const key = (name: string) =>
  act(async () => {
    fireEvent.keyDown(document.activeElement!, { key: name });
    fireEvent.keyUp(document.activeElement!, { key: name });
  });
const focusChosen = () => act(async () => document.querySelector<HTMLElement>('[role=gridcell] [tabindex="0"]')!.focus());

it('takes the first click as the arrival and the second as the departure', async () => {
  const calendar = open();

  await click('12 January');
  expect([calendar.chosen, calendar.waiting()]).toEqual([[], '2099-01-12']);

  await click('15 January');
  expect([calendar.chosen, calendar.waiting()]).toEqual([['2099-01-12 2099-01-15'], null]);
});

it('asks for at least one night: the arrival clicked again is still only the arrival', async () => {
  const calendar = open();

  await click('12 January');
  await click('12 January');
  expect([calendar.chosen, calendar.waiting()]).toEqual([[], '2099-01-12']);

  await click('13 January');
  expect(calendar.chosen).toEqual(['2099-01-12 2099-01-13']);
});

it('takes a day before the arrival as the arrival again', async () => {
  const calendar = open();

  await click('20 January');
  await click('14 January');
  expect([calendar.chosen, calendar.waiting()]).toEqual([[], '2099-01-14']);

  await click('16 January');
  expect(calendar.chosen).toEqual(['2099-01-14 2099-01-16']);
});

it('does not let an earlier day than the first be chosen, nor shown in earlier weeks', async () => {
  const calendar = open();

  await click('5 January');

  expect([calendar.chosen, calendar.waiting()]).toEqual([[], null]);
  expect(cell('5 January').getAttribute('aria-disabled')).toBe('true');
  expect(screen.getByRole('button', { name: 'Earlier' })).toHaveProperty('disabled', true);
});

it('chooses with the keyboard, over the days that cannot be chosen too', async () => {
  const calendar = open();
  await focusChosen();

  // Today cannot be chosen.
  await key('ArrowLeft');
  await key('Enter');
  expect(calendar.waiting()).toBeNull();

  await key('ArrowDown');
  await key('Enter');
  expect(calendar.waiting()).toBe('2099-01-12');

  // The focus has moved to the next day.
  await key('ArrowRight');
  await key('Enter');
  expect(calendar.chosen).toEqual(['2099-01-12 2099-01-14']);
});

it('keeps a waiting arrival through a change of the month, to a departure in the next one', async () => {
  const calendar = open(day(1, 5));
  expect(screen.getByText('January 2099 – February 2099')).toBeTruthy();

  await click('28 January');
  await act(async () => void fireEvent.click(screen.getByRole('button', { name: 'Later' })));
  expect(screen.getByText('February 2099 – March 2099')).toBeTruthy();
  expect(calendar.waiting()).toBe('2099-01-28');

  await click('12 February');
  expect(calendar.chosen).toEqual(['2099-01-28 2099-02-12']);
});

it('opens at the week of an arrival that is far ahead', () => {
  open(day(1, 5), day(6, 10));

  expect(cell('10 June')).toBeTruthy();
  expect(screen.getByRole('button', { name: 'Earlier' })).toHaveProperty('disabled', false);
});
