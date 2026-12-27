import { previewDates } from '../../../made-up';
import type { Reservation } from '../read-model';

export type DateChoice = 'keep' | 'confirm' | { start: string; end: string };

/** No write endpoint is called during screen acceptance. */
export function changeDates(row: Reservation, choice: DateChoice) {
  return import.meta.env.DEV ? previewDates(row, choice) : 'failed';
}
