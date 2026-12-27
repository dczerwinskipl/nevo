import { type CalendarDate, getDayOfWeek, startOfWeek } from '@internationalized/date';
import { cn, Typography, useWorkspaceCapabilities } from '@nevo/ui';
import {
  CalendarCell,
  CalendarGrid,
  CalendarGridBody,
  CalendarGridHeader,
  CalendarHeaderCell,
  I18nProvider,
  RangeCalendar,
} from 'react-aria-components';

import { CalendarHeading } from './CalendarHeading';
import type { StayDays } from './choiceOf';

export interface StayViewProps {
  /** The stay that is shown in a frame. */
  stay: StayDays;
  /** Nights that others have, `yyyy-MM-dd`. */
  taken: ReadonlySet<string>;
  today: CalendarDate;
  locale: string;
  labels: {
    calendar: string;
    earlier: string;
    later: string;
    today: string;
    /** The key of the hatched nights. */
    takenKey: string;
    presentDay: (day: string) => string;
    takenDay: (day: string) => string;
  };
}

const HATCHED =
  'bg-[repeating-linear-gradient(135deg,color-mix(in_srgb,var(--color-content-muted)_38%,transparent)_0_1px,transparent_1px_5px)]';

const WEEKS = 5;
const ROW_GAP = 2;

/**
 * Makes the hatching run on from one night to the next. All cells show their own part of one pattern as large as
 * the grid, so the stripes do not start again at each corner. The calendar has to be the CSS container.
 */
function hatchingAt(day: CalendarDate, firstShown: CalendarDate, rowHeight: number) {
  const column = getDayOfWeek(day, 'en-GB', 'mon');
  // The calendar pages by whole views, so the row of a day is its week counted from the first one, within a view.
  const week = Math.floor(day.compare(firstShown) / 7);
  const row = ((week % WEEKS) + WEEKS) % WEEKS;
  const pitch = rowHeight + ROW_GAP;

  return {
    backgroundPosition: `calc(${-column} * 100cqw / 7) ${-row * pitch}px`,
    backgroundSize: `100cqw ${WEEKS * pitch}px`,
  };
}

/** The same five weeks as for choosing a stay, only for looking: they begin with the week of the arrival. */
export function StayView({ stay, taken, today, locale, labels }: StayViewProps) {
  const { supportsSplit } = useWorkspaceCapabilities();
  const rowHeight = supportsSplit ? 36 : 44;
  const firstShown = startOfWeek(stay.arrival, 'en-GB', 'mon');

  return (
    <I18nProvider locale={locale}>
      <RangeCalendar
        aria-label={labels.calendar}
        className="@container grid gap-1"
        defaultFocusedValue={stay.arrival}
        firstDayOfWeek="mon"
        isReadOnly
        selectionAlignment="start"
        value={null}
        visibleDuration={{ weeks: WEEKS }}
      >
        <CalendarHeading labels={labels} locale={locale} />
        <CalendarGrid
          className="w-full table-fixed border-separate border-spacing-x-0 border-spacing-y-0.5"
          render={(props) => <table {...props} aria-label={labels.calendar} />}
          weekdayStyle="short"
        >
          <CalendarGridHeader>
            {(weekday) => (
              <CalendarHeaderCell className="pb-1">
                <Typography as="span" className="text-content-secondary" variant="label-sm">
                  {weekday.replace('.', '')}
                </Typography>
              </CalendarHeaderCell>
            )}
          </CalendarGridHeader>
          <CalendarGridBody>
            {(day) => {
              const first = day.compare(stay.arrival) === 0;
              const last = day.compare(stay.departure) === 0;
              const present = day.compare(stay.arrival) >= 0 && day.compare(stay.departure) <= 0;
              const isTaken = taken.has(day.toString());

              return (
                <CalendarCell
                  className={({ isFocusVisible }) =>
                    cn(
                      'relative flex flex-col items-center justify-center outline-none',
                      supportsSplit ? 'h-9' : 'h-11',
                      day.compare(today) < 0 ? 'text-content-muted' : 'text-content-primary',
                      isTaken && HATCHED,
                      isTaken && 'text-content-secondary',
                      present && 'bg-surface-selected text-content-primary',
                      first && 'rounded-l-control shadow-[inset_2px_0_0_var(--color-content-primary)]',
                      last && 'rounded-r-control shadow-[inset_-2px_0_0_var(--color-content-primary)]',
                      isFocusVisible && 'ring-2 ring-focus-ring ring-inset',
                    )
                  }
                  date={day}
                  style={isTaken ? hatchingAt(day, firstShown, rowHeight) : undefined}
                  render={(props) => {
                    const name = props['aria-label'] ?? '';
                    const named = present ? labels.presentDay(name) : name;

                    return <div {...props} aria-label={isTaken ? labels.takenDay(named) : named} />;
                  }}
                >
                  {({ formattedDate }) => {
                    const note =
                      day.compare(today) === 0
                        ? labels.today
                        : day.day === 1
                          ? new Intl.DateTimeFormat(locale, { month: 'short', timeZone: 'UTC' })
                              .format(day.toDate('UTC'))
                              .replace('.', '')
                          : undefined;

                    return (
                      <>
                        {note ? (
                          <Typography aria-hidden as="span" className="absolute top-0" variant="label-sm">
                            {note}
                          </Typography>
                        ) : null}
                        <Typography as="span" className={cn('tabular-nums', note && 'mt-2')} variant="body-sm">
                          {formattedDate}
                        </Typography>
                      </>
                    );
                  }}
                </CalendarCell>
              );
            }}
          </CalendarGridBody>
        </CalendarGrid>
      </RangeCalendar>
      {taken.size ? (
        <div className="mt-2 flex items-center gap-2">
          <span aria-hidden className={cn('h-3 w-4 rounded-sm', HATCHED)} />
          <Typography as="span" className="text-content-secondary" variant="body-sm">
            {labels.takenKey}
          </Typography>
        </div>
      ) : null}
    </I18nProvider>
  );
}
