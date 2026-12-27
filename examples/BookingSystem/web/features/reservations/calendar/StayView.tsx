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
  'bg-[repeating-linear-gradient(135deg,transparent_0,transparent_4px,var(--color-border-strong)_4px,var(--color-border-strong)_5px)]';

/** The same five weeks as for choosing a stay, only for looking: they begin with the week of the arrival. */
export function StayView({ stay, taken, today, locale, labels }: StayViewProps) {
  const { supportsSplit } = useWorkspaceCapabilities();

  return (
    <I18nProvider locale={locale}>
      <RangeCalendar
        aria-label={labels.calendar}
        className="grid gap-1"
        defaultFocusedValue={stay.arrival}
        firstDayOfWeek="mon"
        isReadOnly
        selectionAlignment="start"
        value={null}
        visibleDuration={{ weeks: 5 }}
      >
        <CalendarHeading labels={labels} locale={locale} />
        <CalendarGrid
          className="w-full table-fixed border-collapse"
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
                      present && 'border-y-2 border-content-primary bg-surface-selected text-content-primary',
                      first && 'rounded-l-control border-l-2',
                      last && 'rounded-r-control border-r-2',
                      isFocusVisible && 'ring-2 ring-focus-ring ring-inset',
                    )
                  }
                  date={day}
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
          <span aria-hidden className={cn('size-4', HATCHED)} />
          <Typography as="span" className="text-content-secondary" variant="body-sm">
            {labels.takenKey}
          </Typography>
        </div>
      ) : null}
    </I18nProvider>
  );
}
