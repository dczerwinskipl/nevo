import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { localeOf } from '../../../shared/i18n';
import { passedMoment } from '../dayText';
import type { ReservationState } from '../read-model';
import { rowWords } from './rowState';
import { WithTime } from './WithTime';

/** A moment as a time of day, which does not change while a countdown to it runs. */
export function useTimeOfDay() {
  const { i18n } = useTranslation();
  const format = new Intl.DateTimeFormat(localeOf(i18n.language), { timeStyle: 'short' });

  return (moment: number) => format.format(moment);
}

/** What runs is seen and not heard: a screen reader gets until when there is time, which stays the same. */
function Running({ seen, heard }: { seen: ReactNode; heard: string }) {
  return (
    <>
      <span aria-hidden>{seen}</span>
      <span className="sr-only">{heard}</span>
    </>
  );
}

/** The state beside the room. In "Waiting" the time has a column of its own, and only new dates are said here. */
export function StateLine({ state, waiting }: { state: ReservationState; waiting: boolean }) {
  const { t } = useTranslation();
  const timeOfDay = useTimeOfDay();
  if (waiting) {
    return state.kind === 'newDates' ? (
      <span className="block text-content-secondary">{t('reservations.state.newDates')}</span>
    ) : null;
  }
  const words = rowWords(state);

  return (
    <span className={state.kind === 'confirmed' ? 'sr-only' : 'block text-content-secondary'}>
      {'left' in state && state.left ? (
        <Running
          heard={t(`reservations.state.${state.kind}Until`, { time: timeOfDay(state.confirmBy) })}
          seen={<WithTime textKey={words.key} time={words.time} />}
        />
      ) : (
        <WithTime textKey={words.key} time={words.time} />
      )}
    </span>
  );
}

/** The column of "Waiting": how long there is left, or when the time ran out. */
export function WaitingTime({ state, now }: { state: ReservationState; now: number }) {
  const { t, i18n } = useTranslation();
  const timeOfDay = useTimeOfDay();
  if (state.kind === 'confirmed' || state.kind === 'cancelled') {
    return null;
  }
  if (state.left) {
    return (
      <Running
        heard={t('reservations.timeUntil', { time: timeOfDay(state.confirmBy) })}
        seen={<WithTime textKey="reservations.left" time={rowWords(state).time} />}
      />
    );
  }

  const ranOut = passedMoment(state.confirmBy, now, localeOf(i18n.language));

  return (
    <span className="text-content-secondary">
      {t(ranOut.day ? 'reservations.ranOutOn' : 'reservations.ranOutAt', ranOut)}
    </span>
  );
}
