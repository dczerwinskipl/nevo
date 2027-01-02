import { useTranslation } from 'react-i18next';

import { ReviewAlert } from '../../../shared/panel/ReviewAlert';
import type { DatesStep } from './datesStepOf';

const WHY = { cancelled: 'dates.wasCancelled', over: 'dates.over', 'ran-out': 'dates.ranOut' } as const;

/** Above the button after somebody changed the reservation: what that means for the chosen days. */
export function DatesNotice({ step, chosen, fits }: { step: DatesStep; chosen: boolean; fits: boolean }) {
  const { t } = useTranslation();
  if (step.kind === 'open') {
    const hint = !chosen ? 'reservation.changedHint' : fits ? 'dates.checkAgain' : 'dates.noLongerFit';

    return <ReviewAlert hint={t(hint)} title={t('reservation.changed')} />;
  }
  const why = t(step.kind === 'not-now' ? 'dates.waits' : WHY[step.why]);

  return (
    <ReviewAlert
      hint={chosen ? `${why} ${t('dates.stillHere')}` : why}
      title={t(step.kind === 'not-now' ? 'dates.notNow' : 'dates.closed')}
    />
  );
}
