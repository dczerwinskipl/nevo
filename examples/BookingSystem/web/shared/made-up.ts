import { getLocalTimeZone, parseDate, today } from '@internationalized/date';

/**
 * MADE-UP DATA, the only file that invents any. It shows what somebody else did while a room, a hotel or the new dates
 * of a reservation were open, before the backend gives versions and refuses a conflict. Only in development, and only
 * when the address asks for it with `?madeUp=`; the presses it answers send nothing. The Tasks that connect these
 * screens delete their parts, and the last one deletes this file.
 */

/**
 * `changed`: somebody else changed it meanwhile. `gone`: the room was taken out of use, or the hotel deleted.
 * `added`: the room or hotel of "Add" exists already.
 */
export type MadeUpScenario = 'changed' | 'gone' | 'added';

export function madeUpScenario(): MadeUpScenario | undefined {
  if (!import.meta.env.DEV) {
    return undefined;
  }
  const asked = new URLSearchParams(window.location.search).get('madeUp');

  return asked === 'changed' || asked === 'gone' || asked === 'added' ? asked : undefined;
}

/** How long a made-up answer takes, so that the button is seen under way. */
export const MADE_UP_ANSWER_MS = 600;

/** What somebody else saved: one person more for a room, another name for a hotel. */
export const madeUpCapacity = (capacity: number) => capacity + 1;
export const madeUpHotelName = (name?: string) => (name ? `${name} & Spa` : 'Hotel Giewont');

/** What was typed into "Add room" or "Add hotel", for the panel of the one that "exists already". */
export interface MadeUpTyped {
  id: string;
  name: string;
  capacity?: number;
}

let typed: MadeUpTyped | undefined;

export const handOverMadeUp = (values: MadeUpTyped | undefined) => {
  typed = values;
};

export const madeUpTypedFor = (id: string) => (typed?.id === id ? typed : undefined);

/**
 * What happened to the reservation whose new dates are being chosen. `changed`: it is one night longer. `unfit`: it was
 * moved onto the first chosen night. `proposal`: a colleague's new dates wait for half a minute. `cancelled`, `ended`,
 * `ran-out`: new dates are no longer possible.
 */
const DATES = ['changed', 'unfit', 'proposal', 'cancelled', 'ended', 'ran-out'] as const;

export type MadeUpDates = (typeof DATES)[number];

/** How long the made-up proposal of a colleague waits. */
const MADE_UP_PROPOSAL_MS = 30_000;

/** `atOpen`: it happened before the step was opened (`&open`), otherwise it is found by the first press. */
export function madeUpDates(): { scenario: MadeUpDates; atOpen: boolean } | undefined {
  if (!import.meta.env.DEV) {
    return undefined;
  }
  const parameters = new URLSearchParams(window.location.search);
  const scenario = DATES.find((one) => one === parameters.get('madeUp'));

  return scenario && { scenario, atOpen: parameters.has('open') };
}

/** The parts of a reservation that somebody else can have changed. */
interface MadeUpStay {
  start: string;
  end: string;
  status: 'Pending' | 'Confirmed' | 'Cancelled';
  confirmBy: string | null;
  proposal: { start: string; end: string; confirmBy: string } | null;
}

export function madeUpReservation<T extends MadeUpStay>(scenario: MadeUpDates, present: T, arrival?: string): T {
  const later = (day: string, days: number) => parseDate(day).add({ days }).toString();
  const now = Date.now();
  const changes: Record<MadeUpDates, () => Partial<MadeUpStay>> = {
    changed: () => ({ end: later(present.end, 1) }),
    unfit: () => (arrival ? { start: arrival, end: later(arrival, 1) } : {}),
    proposal: () => ({
      proposal: {
        start: later(present.end, 7),
        end: later(present.end, 10),
        confirmBy: new Date(now + MADE_UP_PROPOSAL_MS).toISOString(),
      },
    }),
    cancelled: () => ({ status: 'Cancelled', confirmBy: null, proposal: null }),
    ended: () => {
      const last = today(getLocalTimeZone()).subtract({ days: 1 }).toString();

      return { status: 'Confirmed', start: later(last, -3), end: last, confirmBy: null, proposal: null };
    },
    'ran-out': () => ({ status: 'Pending', confirmBy: new Date(now - 1000).toISOString(), proposal: null }),
  };

  return { ...present, ...changes[scenario]() };
}
