import { startOfWeek, type CalendarDate } from '@internationalized/date';
import { cn, Typography } from '@nevo/ui';
import { useLayoutEffect, useState } from 'react';
import {
  CalendarCell,
  CalendarGrid,
  CalendarGridBody,
  CalendarGridHeader,
  CalendarHeaderCell,
  I18nProvider,
  RangeCalendar,
} from 'react-aria-components';

import { usePhoneWindow } from '../../../shared/page/usePhoneWindow';
import { StayKey } from './StayKey';
import { TakenHatching } from './TakenHatching';
import { CalendarHeading } from './CalendarHeading';
import type { StayDays } from './choiceOf';
import { useArrivalChoice, useFollowedArrival } from './useArrivalChoice';

export interface StayCalendarProps {
  /** `null`: nothing is chosen yet. */
  value: StayDays | null;
  blocked?: ReadonlySet<string>;
  present?: StayDays;
  today: CalendarDate;
  /** Earlier days cannot be chosen. Without it any day can, past ones too. */
  firstDay?: CalendarDate;
  locale: string;
  labels: {
    calendar: string;
    earlier: string;
    later: string;
    today: string;
    takenKey?: string;
    presentKey?: string;
    newKey?: string;
  };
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
  // React Aria's RangeCalendar fixes its visible 5-week window from the initial `focusedValue`; moving focus to
  // `arrival` right after mount keeps the window starting at today's week while focusing the chosen arrival.
  useLayoutEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- intentional post-mount focus shift after RangeCalendar fixes its visible window
    setFocused(arrival);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- run once on mount so later re-renders do not reset user keyboard focus
  }, []);

  return [focused, setFocused] as const;
}

/** Inside the calendar, where its state can be seen. */
function FollowArrival({
  choice,
  onPending,
}: Pick<StayCalendarProps, 'onPending'> & { choice: ReturnType<typeof useArrivalChoice> }) {
  useFollowedArrival(choice, onPending);

  return null;
}

/**
 * The days of a stay: five weeks that are always open, first the arrival and then the departure, at least one night.
 * It knows nothing about rooms or reservations.
 */
export function StayCalendar({
  value,
  blocked,
  present,
  today,
  firstDay,
  locale,
  labels,
  onChange,
  onPending,
}: StayCalendarProps) {
  const phone = usePhoneWindow();
  const choice = useArrivalChoice();
  const [focused, setFocused] = useOpenedAt(value?.arrival ?? present?.arrival ?? today, today, locale);
  const [anchor, setAnchor] = useState<CalendarDate | null>(null);
  const unavailable = (day: CalendarDate) => {
    if (firstDay && day.compare(firstDay) < 0) return true;
    if (!blocked) return false;
    if (!anchor || day.compare(anchor) <= 0) return blocked.has(day.toString());
    return [...blocked].some((night) => night >= anchor.toString() && night < day.toString());
  };
  const weekStart = startOfWeek(today, locale, 'mon');

  return (
    <I18nProvider locale={locale}>
      <RangeCalendar
        aria-label={labels.calendar}
        className="grid gap-1"
        // Leaving the calendar in the middle of a choice gives the former days back.
        commitBehavior="reset"
        firstDayOfWeek="mon"
        focusedValue={focused}
        isDateUnavailable={firstDay && ((day) => unavailable(day as CalendarDate))}
        minValue={firstDay && weekStart}
        onChange={(range) => {
          const period = choice.take(range as { start: CalendarDate; end: CalendarDate });
          if (
            period &&
            ![...(blocked ?? [])].some(
              (night) => night >= period.arrival.toString() && night < period.departure.toString(),
            )
          ) {
            onChange(period);
          }
        }}
        onFocusChange={(day) => setFocused(day as CalendarDate)}
        selectionAlignment="start"
        value={value && { start: value.arrival, end: value.departure }}
        visibleDuration={{ weeks: WEEKS }}
      >
        <CalendarHeading labels={labels} locale={locale} />
        <FollowArrival
          choice={choice}
          onPending={(day) => {
            setAnchor(day);
            onPending(day);
          }}
        />
        <div className="relative">
          <CalendarGrid
            className="w-full table-fixed border-collapse"
            // The grid would add the days of the first month only to its name, and it shows five weeks.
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
              {(day) => (
                <CalendarCell
                  className={({
                    isSelected,
                    isSelectionStart,
                    isSelectionEnd,
                    isDisabled,
                    isUnavailable,
                    isFocusVisible,
                    isHovered,
                  }) =>
                    cn(
                      'relative flex cursor-pointer flex-col items-center justify-center outline-none',
                      phone ? 'h-11' : 'h-9',
                      'text-content-primary',
                      isHovered && !isSelected && 'rounded-control bg-surface-hover',
                      (isDisabled || isUnavailable) && 'cursor-default text-content-muted',
                      present &&
                        day.compare(present.arrival) >= 0 &&
                        day.compare(present.departure) <= 0 &&
                        'bg-surface-selected',
                      present &&
                        day.compare(present.arrival) === 0 &&
                        'rounded-l-control shadow-[inset_2px_0_0_var(--color-content-primary)]',
                      present &&
                        day.compare(present.departure) === 0 &&
                        'rounded-r-control shadow-[inset_-2px_0_0_var(--color-content-primary)]',
                      isSelected && (blocked ? 'bg-action-primary text-content-on-primary' : 'bg-surface-selected'),
                      (isSelectionStart || isSelectionEnd) && 'bg-action-primary text-content-on-primary',
                      isSelectionStart && 'rounded-l-control',
                      isSelectionEnd && 'rounded-r-control',
                      isFocusVisible && 'ring-2 ring-focus-ring ring-inset',
                    )
                  }
                  date={day}
                  // The week of today begins the calendar, so its Monday is called the first available date, which a day
                  // before `firstDay` is not. The words come last in the name of the day.
                  render={(props) => (
                    <div
                      {...props}
                      aria-label={
                        firstDay && day.compare(weekStart) === 0 && day.compare(firstDay) < 0
                          ? // Only the words: while a departure is chosen they are not there, and the date, with its year, is last.
                            props['aria-label']?.replace(/, [^,\d]*$/, '')
                          : props['aria-label']
                      }
                    />
                  )}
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
              )}
            </CalendarGridBody>
          </CalendarGrid>
          {blocked && <TakenHatching rowGap={0} rowHeight={phone ? 44 : 36} taken={blocked} weeks={WEEKS} />}
        </div>
      </RangeCalendar>
      {blocked && <StayKey labels={labels} both taken={!!blocked.size} />}
    </I18nProvider>
  );
}
