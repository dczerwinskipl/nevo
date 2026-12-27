import { useTranslation } from 'react-i18next';

import { leftText, useClock } from '../read-model';

/** "Waiting 3 · 4:12": the number and the shortest time that still runs. */
export function WaitingLabel({ total, confirmBy }: { total: number; confirmBy?: number }) {
  const { t } = useTranslation();
  const now = useClock(confirmBy);
  const left = confirmBy !== undefined && confirmBy > now ? confirmBy - now : undefined;

  return (
    <>
      {t('reservations.views.waiting')}
      {total ? (
        <span className="ml-1.5 font-normal tabular-nums">
          {total}
          {left === undefined ? null : (
            <>
              {' · '}
              <span className="font-semibold text-status-attention">{leftText(left)}</span>
            </>
          )}
        </span>
      ) : null}
    </>
  );
}
