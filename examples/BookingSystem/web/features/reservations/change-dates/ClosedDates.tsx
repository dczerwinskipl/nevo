import { parseDate, type CalendarDate } from '@internationalized/date';
import { DescriptionList } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import type { StayDays } from '../calendar/choiceOf';
import { ProposalFacts } from '../ProposalFacts';
import { stateOf, useClock, confirmByOf, type Reservation } from '../read-model';
import type { DatesStep } from './datesStepOf';

/** New dates cannot be sent: the present stay, a proposal that waits, and the chosen days, to be read only. */
export function ClosedDates({
  reservation,
  step,
  chosen,
  describe,
  today,
}: {
  reservation: Reservation;
  step: DatesStep;
  chosen: StayDays | null;
  describe: (start: CalendarDate, end: CalendarDate) => string;
  today: CalendarDate;
}) {
  const { t } = useTranslation();
  const state = stateOf(reservation, useClock(confirmByOf(reservation)));

  const days = chosen && (
    <DescriptionList.Item>
      <DescriptionList.Term>{t('dates.chosen')}</DescriptionList.Term>
      <DescriptionList.Detail emphasis="primary">{describe(chosen.arrival, chosen.departure)}</DescriptionList.Detail>
    </DescriptionList.Item>
  );

  // The proposal of a colleague says the present stay itself.
  return step.kind === 'not-now' && state.kind === 'newDates' ? (
    <ProposalFacts row={reservation} state={state} today={today}>
      {days}
    </ProposalFacts>
  ) : (
    <DescriptionList>
      <DescriptionList.Item>
        <DescriptionList.Term>{t('dates.present')}</DescriptionList.Term>
        <DescriptionList.Detail>{describe(parseDate(reservation.start), parseDate(reservation.end))}</DescriptionList.Detail>
      </DescriptionList.Item>
      {days}
    </DescriptionList>
  );
}
