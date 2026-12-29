import { Icon, Typography } from '@nevo/ui';
import type { Ref } from 'react';
import { useTranslation } from 'react-i18next';

import type { PanelKind } from './panelState';

const TITLES: Record<PanelKind, string> = {
  unconfirmed: 'reservation.unconfirmed',
  ranOut: 'reservation.ranOutAt',
  ranOutTaken: 'reservation.ranOutAt',
  ranOutRefused: 'reservation.ranOutAt',
  ranOutUnchecked: 'reservation.ranOutAt',
  ranOutChecking: 'reservation.ranOutAt',
  tooLate: 'reservation.ranOutAt',
  confirmed: 'reservation.confirmed',
  ended: 'reservation.ended',
  newDates: 'reservation.newDates',
  newDatesRanOut: 'reservation.newDatesRanOut',
  newDatesRanOutTaken: 'reservation.newDatesRanOut',
  newDatesRanOutRefused: 'reservation.newDatesRanOut',
  newDatesRanOutUnchecked: 'reservation.newDatesRanOut',
  newDatesRanOutChecking: 'reservation.newDatesRanOut',
  cancelled: 'reservation.cancelled',
};

const HINTS: Partial<Record<PanelKind, readonly string[]>> = {
  ranOut: ['reservation.stillFree'],
  ranOutTaken: ['reservation.notFree', 'reservation.maybeOwn'],
  ranOutRefused: ['reservation.notFree', 'reservation.confirmRefused'],
  ranOutUnchecked: ['reservation.freeUnknown'],
  newDatesRanOutTaken: ['reservation.notFree', 'reservation.maybeOwn'],
  newDatesRanOutRefused: ['reservation.notFree', 'reservation.confirmNewRefused'],
  newDatesRanOutUnchecked: ['reservation.freeUnknown'],
  tooLate: ['reservation.arrivalPassed'],
};

/**
 * The state in words, and what it means where that is not plain. Its change is read to a screen reader, and after an
 * action that took its button away the focus comes here.
 */
export function StateBlock({
  kind,
  ranOut: moment,
  outOfUse,
  ref,
}: {
  kind: PanelKind;
  /** When the time ran out: the time of day, and the day when that was not today. */
  ranOut?: { time: string; day?: string };
  outOfUse: boolean;
  ref: Ref<HTMLDivElement>;
}) {
  const { t } = useTranslation();
  const ranOut = TITLES[kind] === 'reservation.ranOutAt';
  const title = ranOut && moment?.day ? 'reservation.ranOutOn' : TITLES[kind];
  const roomGone = kind === 'ranOutTaken' || kind === 'ranOutRefused';
  const hints = [...(HINTS[kind] ?? []), ...(roomGone && outOfUse ? ['reservation.outOfUse'] : [])];

  return (
    <div aria-live="polite" className="grid gap-1 rounded-control" data-panel-state ref={ref} tabIndex={-1}>
      <p className="m-0 flex items-center gap-2 text-content-primary">
        {ranOut ? <Icon className="shrink-0 text-status-attention" decorative name="triangle-alert" /> : null}
        {kind === 'confirmed' ? <Icon className="shrink-0 text-status-success" decorative name="circle-check" /> : null}
        <Typography as="span" variant="title-sm">
          {t(title, { ...moment })}
        </Typography>
      </p>
      {hints.map((hint) => (
        <Typography as="p" className="m-0 text-content-secondary" key={hint} variant="body-md">
          {t(hint)}
        </Typography>
      ))}
    </div>
  );
}
