import { useTranslation } from 'react-i18next';

import type { ReservationState } from '../read-model';
import { rowWords } from './rowState';
import { WithTime } from './WithTime';

/** The state beside the room. In "Waiting" the time has a column of its own, and only new dates are said here. */
export function StateLine({ state, waiting }: { state: ReservationState; waiting: boolean }) {
  const { t } = useTranslation();
  if (waiting) {
    return state.kind === 'newDates' ? (
      <span className="block text-content-secondary">{t('reservations.state.newDates')}</span>
    ) : null;
  }
  const words = rowWords(state);

  return (
    <span className={state.kind === 'confirmed' ? 'sr-only' : 'block text-content-secondary'}>
      <WithTime textKey={words.key} time={words.time} />
    </span>
  );
}

/** The column of "Waiting": how long there is left, or when the time ran out. */
export function WaitingTime({ state }: { state: ReservationState }) {
  const { t, i18n } = useTranslation();
  if (state.kind === 'confirmed' || state.kind === 'cancelled') {
    return null;
  }
  if (state.left) {
    return <WithTime textKey="reservations.left" time={rowWords(state).time} />;
  }
  const clock = new Intl.DateTimeFormat(i18n.language === 'pl' ? 'pl' : 'en-GB', { timeStyle: 'short' });

  return (
    <span className="text-content-secondary">
      {t('reservations.ranOutAt', { time: clock.format(state.confirmBy) })}
    </span>
  );
}
