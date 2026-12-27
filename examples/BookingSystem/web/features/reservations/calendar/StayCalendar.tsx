import { startOfWeek, type CalendarDate } from '@internationalized/date';
import { cn, IconButton, Typography, useWorkspaceCapabilities } from '@nevo/ui';
import { ChevronLeft, ChevronRight } from 'lucide-react';
import { useContext, useEffect, useLayoutEffect, useRef, useState, type RefObject } from 'react';
import {
  CalendarCell,
  CalendarGrid,
  CalendarGridBody,
  CalendarGridHeader,
  CalendarHeaderCell,
  I18nProvider,
  RangeCalendar,
  RangeCalendarStateContext,
} from 'react-aria-components';

export interface StayDays {
  arrival: CalendarDate;
  departure: CalendarDate;
}

export interface StayCalendarProps {
  value: StayDays;
  today: CalendarDate;
  /** Earlier days cannot be chosen. */
  firstDay: CalendarDate;
  locale: string;
  labels: { calendar: string; earlier: string; later: string; today: string };
  onChange: (value: StayDays) => void;
  /** The arrival that waits for its departure; `null` when nothing waits. */
  onPending: (arrival: CalendarDate | null) => void;
}

const WEEKS = 5;

/** Five weeks begin with the week of today when the chosen arrival is in them, and with its week otherwise. */
function useOpenedAt(arrival: CalendarDate, today: CalendarDate, locale: string) {
  const [focused, setFocused] = useState(() => {
    const last = startOfWeek(today, locale, 'mon').add({ weeks: WEEKS }).subtract({ days: 1 });

    return arrival.compare(last) <= 0 ? today : arrival;
  });
  // The weeks are fixed by the first focused day; then the focus is on the arrival.
  useLayoutEffect(() => setFocused(arrival), []); // eslint-disable-line react-hooks/exhaustive-deps

  return [focused, setFocused] as const;
}

/** The heading with the months and the way to other weeks, and what the calendar says about the chosen arrival. */
function Weeks({
  locale,
  labels,
  anchor,
  restart,
  onPending,
  onRestarted,
}: Pick<StayCalendarProps, 'locale' | 'labels' | 'onPending'> & {
  anchor: RefObject<CalendarDate | null>;
  restart: CalendarDate | null;
  onRestarted: () => void;
}) {
  const state = useContext(RangeCalendarStateContext)!;
  const pending = state.anchorDate as CalendarDate | null;

  useEffect(() => {
    anchor.current = pending;
    onPending(pending ?? restart);
  }, [pending?.toString(), restart?.toString()]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    if (restart) {
      state.setAnchorDate(restart);
      onRestarted();
    }
  }, [restart]); // eslint-disable-line react-hooks/exhaustive-deps

  const month = (day: CalendarDate) =>
    new Intl.DateTimeFormat(locale, { month: 'long', year: 'numeric', timeZone: 'UTC' }).format(day.toDate('UTC'));
  const { start, end } = state.visibleRange;
  const title = month(start) === month(end) ? month(start) : `${month(start)} – ${month(end)}`;

  return (
    <div className="flex items-center justify-between gap-2">
      <Typography as="span" className="text-content-primary" variant="title-sm">
        {title}
      </Typography>
      <span className="flex gap-1">
        <IconButton
          aria-label={labels.earlier}
          disabled={state.isPreviousVisibleRangeInvalid()}
          icon={ChevronLeft}
          onClick={() => state.focusPreviousPage()}
          type="button"
        />
        <IconButton
          aria-label={labels.later}
          icon={ChevronRight}
          onClick={() => state.focusNextPage()}
          type="button"
        />
      </span>
    </div>
  );
}

/**
 * The days of a stay: five weeks that are always open, first the arrival and then the departure, at least one night.
 * It knows nothing about rooms or reservations.
 */
export function StayCalendar({ value, today, firstDay, locale, labels, onChange, onPending }: StayCalendarProps) {
  const { supportsSplit } = useWorkspaceCapabilities();
  const anchor = useRef<CalendarDate | null>(null);
  const [restart, setRestart] = useState<CalendarDate | null>(null);
  const [focused, setFocused] = useOpenedAt(value.arrival, today, locale);

  return (
    <I18nProvider locale={locale}>
      <RangeCalendar
        aria-label={labels.calendar}
        className="grid gap-1"
        // Leaving the calendar in the middle of a choice gives the former days back.
        commitBehavior="reset"
        firstDayOfWeek="mon"
        focusedValue={focused}
        isDateUnavailable={(day) => day.compare(firstDay) < 0}
        minValue={startOfWeek(today, locale, 'mon')}
        onChange={(range) => {
          const { start, end } = range as { start: CalendarDate; end: CalendarDate };
          // A second click on the arrival, or before it, chooses the arrival again.
          if (start.compare(end) === 0 || anchor.current?.compare(end) === 0) {
            setRestart(start);
          } else {
            onChange({ arrival: start, departure: end });
          }
        }}
        onFocusChange={(day) => setFocused(day as CalendarDate)}
        selectionAlignment="start"
        value={{ start: value.arrival, end: value.departure }}
        visibleDuration={{ weeks: WEEKS }}
      >
        <Weeks
          anchor={anchor}
          labels={labels}
          locale={locale}
          onPending={onPending}
          onRestarted={() => setRestart(null)}
          restart={restart}
        />
        <CalendarGrid className="w-full table-fixed border-collapse" weekdayStyle="short">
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
            {(day) => (
              <CalendarCell
                className={({ isSelected, isSelectionStart, isSelectionEnd, isDisabled, isUnavailable, isFocusVisible, isHovered }) =>
                  cn(
                    'relative flex cursor-pointer flex-col items-center justify-center outline-none',
                    supportsSplit ? 'h-9' : 'h-11',
                    'text-content-primary',
                    isHovered && !isSelected && 'rounded-control bg-surface-hover',
                    (isDisabled || isUnavailable) && 'cursor-default text-content-muted',
                    isSelected && 'bg-surface-selected',
                    (isSelectionStart || isSelectionEnd) && 'bg-action-primary text-content-on-primary',
                    isSelectionStart && 'rounded-l-control',
                    isSelectionEnd && 'rounded-r-control',
                    isFocusVisible && 'ring-2 ring-focus-ring ring-inset',
                  )
                }
                date={day}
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
            )}
          </CalendarGridBody>
        </CalendarGrid>
      </RangeCalendar>
    </I18nProvider>
  );
}
