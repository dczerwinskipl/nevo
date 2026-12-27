import type { CalendarDate } from '@internationalized/date';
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
import { StayKey } from './StayKey';
import { TakenHatching } from './TakenHatching';

export interface StayViewProps {
  /** The stay that is shown in a frame. */
  stay: StayDays;
  proposed?: StayDays;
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
    presentKey?: string;
    newKey?: string;
    takenKey: string;
    presentDay: (day: string) => string;
    takenDay: (day: string) => string;
  };
}

const WEEKS = 5;
const ROW_GAP = 2;

/** The same five weeks as for choosing a stay, only for looking: they begin with the week of the arrival. */
export function StayView({ stay, proposed, taken, today, locale, labels }: StayViewProps) {
  const { supportsSplit } = useWorkspaceCapabilities();
  const rowHeight = supportsSplit ? 36 : 44;

  return (
    <I18nProvider locale={locale}>
      <RangeCalendar
        aria-label={labels.calendar}
        className="grid gap-1"
        defaultFocusedValue={proposed && proposed.arrival.compare(stay.arrival) < 0 ? proposed.arrival : stay.arrival}
        firstDayOfWeek="mon"
        isReadOnly
        selectionAlignment="start"
        value={null}
        visibleDuration={{ weeks: WEEKS }}
      >
        <CalendarHeading labels={labels} locale={locale} />
        <div className="relative">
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
                const blue = proposed && day.compare(proposed.arrival) >= 0 && day.compare(proposed.departure) <= 0;
                const isTaken = taken.has(day.toString());

                return (
                  <CalendarCell
                    className={({ isFocusVisible }) =>
                      cn(
                        'relative flex flex-col items-center justify-center outline-none',
                        supportsSplit ? 'h-9' : 'h-11',
                        day.compare(today) < 0 ? 'text-content-muted' : 'text-content-primary',
                        isTaken && 'text-content-secondary',
                        present && 'bg-surface-selected text-content-primary',
                        first && 'rounded-l-control shadow-[inset_2px_0_0_var(--color-content-primary)]',
                        last && 'rounded-r-control shadow-[inset_-2px_0_0_var(--color-content-primary)]',
                        blue && 'bg-action-primary text-content-on-primary',
                        blue && day.compare(proposed.arrival) === 0 && 'rounded-l-control',
                        blue && day.compare(proposed.departure) === 0 && 'rounded-r-control',
                        isFocusVisible && 'ring-2 ring-focus-ring ring-inset',
                      )
                    }
                    date={day}
                    render={(props) => {
                      const name = props['aria-label'] ?? '';
                      const named = present ? labels.presentDay(name) : blue ? name + ', ' + labels.newKey : name;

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
                            <Typography aria-hidden as="span" className="absolute top-0 z-[2]" variant="label-sm">
                              {note}
                            </Typography>
                          ) : null}
                          <Typography
                            as="span"
                            className={cn('relative z-[2] tabular-nums', note && 'mt-2')}
                            variant="body-sm"
                          >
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
          <TakenHatching rowGap={ROW_GAP} rowHeight={rowHeight} taken={taken} weeks={WEEKS} />
        </div>
      </RangeCalendar>
      <StayKey labels={labels} both={!!proposed} taken={!!taken.size} />
    </I18nProvider>
  );
}
