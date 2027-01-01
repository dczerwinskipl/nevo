import { parseDate } from '@internationalized/date';

import { isRecord } from '../../../shared/step/steps';
import type { StayDays } from '../calendar/choiceOf';

/** What a tab keeps of "Change dates": the chosen days, and what they belong to. */
export interface KeptDays extends StayDays {
  /** The version the user had seen when they chose. */
  version: string;
  hotelId: string;
}

export function keptDaysOf(kept: unknown): KeptDays | undefined {
  if (!isRecord(kept)) {
    return undefined;
  }
  const { arrival, departure, version, hotelId } = kept;
  if (typeof arrival !== 'string' || typeof departure !== 'string' || typeof version !== 'string') {
    return undefined;
  }
  try {
    const days = { arrival: parseDate(arrival), departure: parseDate(departure) };

    return typeof hotelId === 'string' ? { ...days, version, hotelId } : undefined;
  } catch {
    return undefined;
  }
}
