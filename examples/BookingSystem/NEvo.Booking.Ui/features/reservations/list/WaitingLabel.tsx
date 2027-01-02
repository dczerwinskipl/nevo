import { useTranslation } from 'react-i18next';

import { leftText, useClock } from '../read-model';
import { useTimeOfDay } from './StateText';

/** "Waiting 3 · 4:12": the number and the shortest time that still runs. */
export function WaitingLabel({ total, confirmBy }: { total: number; confirmBy?: number }) {
  const { t } = useTranslation();
  const timeOfDay = useTimeOfDay();
  const now = useClock(confirmBy);
  const left = confirmBy !== undefined && confirmBy > now ? confirmBy - now : undefined;

  return (
    <>
      {t('reservations.views.waiting')}
      {total ? (
        <>
          {' '}
          <span className="ml-0.75 font-normal tabular-nums">
            {total}
            {left === undefined ? null : (
              <>
                <span aria-hidden>
                  {' · '}
                  <span className="font-semibold text-status-attention">{leftText(left)}</span>
                </span>
                <span className="sr-only">, {t('reservations.timeUntil', { time: timeOfDay(confirmBy!) })}</span>
              </>
            )}
          </span>
        </>
      ) : null}
    </>
  );
}
