import { Typography } from '@nevo/ui';
import type { Ref } from 'react';
import { useTranslation } from 'react-i18next';

import type { Reservation } from '../read-model';
import type { DatesStep } from './datesStepOf';

const STATES = {
  cancelled: 'reservation.cancelled',
  over: 'reservation.ended',
  'ran-out': 'reservation.unconfirmed',
} as const;

/**
 * The room and the present state of the reservation. After a change by somebody else (`marked`) it is what takes the
 * focus when the pressed button cannot be used any more.
 */
export function DatesHeading({
  reservation,
  step,
  days,
  marked,
  ref,
}: {
  reservation: Reservation;
  step: DatesStep;
  /** The present days, while they are not said below. */
  days?: string;
  marked: boolean;
  ref: Ref<HTMLDivElement>;
}) {
  const { t } = useTranslation();

  return (
    <div className="rounded-control" data-panel-state={marked || undefined} ref={ref} tabIndex={marked ? -1 : undefined}>
      <Typography as="h3" variant="title-md" className="m-0 break-words">
        {reservation.roomName ?? t('reservations.noName')}
      </Typography>
      {step.kind !== 'open' && (
        <Typography as="p" variant="title-sm" className="m-0 text-content-primary">
          {t(step.kind === 'not-now' ? 'reservation.newDates' : STATES[step.why])}
        </Typography>
      )}
      {days && (
        <Typography as="p" variant="body-sm" className="m-0 text-content-secondary">
          {days}
        </Typography>
      )}
    </div>
  );
}
