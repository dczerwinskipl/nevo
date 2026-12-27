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
    new RegExp(`(^|, )\\w+day, ${label} 2099($| selected|,)`).test(one.getAttribute('aria-label')!),
  )!;
const click = (label: string) => act(async () => void fireEvent.click(cell(label)));
const key = (name: string) =>
  act(async () => {
    fireEvent.keyDown(document.activeElement!, { key: name });
    fireEvent.keyUp(document.activeElement!, { key: name });
  });
/** A mouse has a size; a press without one is taken for the press of a screen reader. */
const pointer = (type: 'pointerDown' | 'pointerUp' | 'pointerOver' | 'pointerOut' | 'click', label: string) =>
  act(async () =>
    void fireEvent[type](cell(label), {
      pointerType: 'mouse',
      pointerId: 1,
      button: 0,
      width: 1,
      height: 1,
      isPrimary: true,
      detail: 1,
    }),
  );
const drag = async (from: string, to: string) => {
  await pointer('pointerDown', from);
  await pointer('pointerOut', from);
  await pointer('pointerOver', to);
  await pointer('pointerUp', to);
};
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

// The calendar opens with 6 to 8 January chosen.
it.each([
  ['the arrival to an earlier day, which keeps the departure', '6 January', '5 January', '2099-01-05 2099-01-08', day(1, 2)],
  ['the arrival to a later day, which keeps the departure', '6 January', '7 January', '2099-01-07 2099-01-08', day(1, 5)],
  ['the departure, which keeps the arrival', '8 January', '12 January', '2099-01-06 2099-01-12', day(1, 5)],
  ['new days', '13 January', '15 January', '2099-01-13 2099-01-15', day(1, 5)],
  ['new days backwards', '15 January', '13 January', '2099-01-13 2099-01-15', day(1, 5)],
])('takes a drag of %s', async (_, from, to, period, today) => {
  const calendar = open(today, day(1, 6));

  await drag(from, to);

  expect([calendar.chosen, calendar.waiting()]).toEqual([[period], null]);
});

it('does not ask for a departure while the arrival is dragged', async () => {
  const calendar = open(day(1, 4), day(1, 6));

  await pointer('pointerDown', '6 January');

  expect(calendar.waiting()).toBeNull();
});

it('starts a new choice when the arrival of the chosen days is clicked', async () => {
  const calendar = open(day(1, 4), day(1, 6));

  await pointer('pointerDown', '6 January');
  await pointer('pointerUp', '6 January');
  // The press is finished by the click that follows it.
  await pointer('click', '6 January');
  expect([calendar.chosen, calendar.waiting()]).toEqual([[], '2099-01-06']);

  await click('9 January');
  expect(calendar.chosen).toEqual(['2099-01-06 2099-01-09']);
});

it('calls no day that cannot be chosen available, and names its table without days', () => {
  open();
  const names = [...document.querySelectorAll('[role=gridcell] [role=button]')].map((one) =>
    one.getAttribute('aria-label')!,
  );

  expect(names[0]).toBe('Monday, 5 January 2099');
  expect(names.filter((name) => name.includes('available'))).toEqual([]);
  expect(screen.getByRole('grid').getAttribute('aria-label')).toBe('Days');
});

it('keeps the date of the first day while a departure is being chosen', async () => {
  // Wednesday: the Monday before it cannot be chosen.
  open(day(1, 7));
  const first = () => document.querySelector('[role=gridcell] [role=button]')!.getAttribute('aria-label');
  expect(first()).toBe('Monday, 5 January 2099');

  await click('12 January');

  expect(first()).toBe('Monday, 5 January 2099');
});

function openBlocked(blocked: ReadonlySet<string>, today = day(1, 5)) {
  const chosen: string[] = [];
  let waiting: string | null = null;

  function Holder() {
    const [value, setValue] = useState<StayDays | null>(null);

    return h(StayCalendar, {
      value,
      blocked,
      present: { arrival: day(1, 10), departure: day(1, 13) },
      today,
      firstDay: today.add({ days: 1 }),
      locale: 'en-GB',
      labels: {
        calendar: 'Days',
        earlier: 'Earlier',
        later: 'Later',
        today: 'today',
        presentKey: 'present dates',
        newKey: 'new dates',
        takenKey: 'taken nights',
      },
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

it('forbids blocked nights as arrival, allows starting on departure and ending on a blocked arrival by mouse', async () => {
  // Present stay 10–13 January -> nights 10, 11, 12 blocked.
  const calendar = openBlocked(new Set(['2099-01-10', '2099-01-11', '2099-01-12']));

  // Blocked night cannot be chosen as arrival.
  await click('10 January');
  await click('11 January');
  expect([calendar.chosen, calendar.waiting()]).toEqual([[], null]);

  // Arrival before blocked nights can end on the first blocked day (7 -> 10), cannot cross into 11.
  await click('7 January');
  expect(calendar.waiting()).toBe('2099-01-07');
  expect(cell('11 January').getAttribute('aria-disabled')).toBe('true');
  expect(cell('10 January').getAttribute('aria-disabled')).toBeNull();
  await click('10 January');
  expect(calendar.chosen).toEqual(['2099-01-07 2099-01-10']);

  // Departure of present stay (13 January) can be chosen as arrival.
  await click('13 January');
  expect(calendar.waiting()).toBe('2099-01-13');
  await click('16 January');
  expect(calendar.chosen).toEqual(['2099-01-07 2099-01-10', '2099-01-13 2099-01-16']);
});

it('handles blocked nights by keyboard', async () => {
  // Present stay 10–13 January -> nights 10, 11, 12 blocked; initial focus is on 10 January (present arrival).
  const calendar = openBlocked(new Set(['2099-01-10', '2099-01-11', '2099-01-12']));
  await focusChosen();

  // Pressing Enter on blocked 10 January does nothing.
  await key('Enter');
  expect(calendar.waiting()).toBeNull();

  // Move left to 8 January (free), press Enter -> arrival 8 January.
  await key('ArrowLeft');
  await key('ArrowLeft');
  await key('Enter');
  expect(calendar.waiting()).toBe('2099-01-08');

  // Move right to 10 January (first blocked day, valid departure!) and press Enter.
  // Note: after choosing arrival 8 January, focus stays on 8 or moves to 9; navigate explicitly to 10 January.
  while (!document.activeElement?.getAttribute('aria-label')?.includes('10 January')) {
    await key('ArrowRight');
  }
  await key('Enter');
  expect(calendar.chosen).toEqual(['2099-01-08 2099-01-10']);
});
