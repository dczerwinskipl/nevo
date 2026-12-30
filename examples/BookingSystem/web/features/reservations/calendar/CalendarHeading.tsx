import type { CalendarDate } from '@internationalized/date';
import { IconButton, Typography } from '@nevo/ui';
import { ChevronLeft, ChevronRight } from 'lucide-react';
import { useContext } from 'react';
import { RangeCalendarStateContext } from 'react-aria-components';

/** The months that are shown and the way to other weeks. */
export function CalendarHeading({ locale, labels }: { locale: string; labels: { earlier: string; later: string } }) {
  const state = useContext(RangeCalendarStateContext)!;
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
