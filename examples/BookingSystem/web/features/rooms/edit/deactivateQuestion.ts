import type { TFunction } from 'i18next';

import type { Reservation } from '../../reservations/read-model';

/** How many current reservations of a room are unconfirmed (`Pending`). */
export const unconfirmedCount = (rows: readonly Reservation[] | undefined) =>
  rows?.filter((row) => row.status === 'Pending').length ?? 0;

/** The question before taking a room out of use, including how many reservations are not confirmed. */
export function deactivateQuestion(rows: readonly Reservation[] | undefined, t: TFunction): string {
  const pending = unconfirmedCount(rows);

  return [
    t('rooms.warning'),
    rows === undefined ? t('rooms.unknown') : rows.length > 0 ? t('rooms.valid') : '',
    pending > 0 ? t('rooms.pending', { count: pending }) : '',
    pending > 0 ? t('rooms.after') : '',
  ]
    .filter(Boolean)
    .join(' ');
}
