import { getLocalTimeZone, today } from '@internationalized/date';

/**
 * MADE-UP DATA, the only file that invents any. It shows what is not connected yet: a room that "Add room" finds added
 * already, and what a tab keeps over a reload. Only in development, and only when the address asks for it with
 * `?madeUp=`; the press it answers sends nothing. The Tasks that connect these screens delete it.
 */

/** `?madeUp=added`: the room of "Add room" exists already. */
export const madeUpRoomAdded = () =>
  import.meta.env.DEV && new URLSearchParams(window.location.search).get('madeUp') === 'added';

/** What was typed into "Add room", for the panel of the room that "exists already". */
export interface MadeUpTyped {
  id: string;
  name: string;
  capacity: number;
}

let typed: MadeUpTyped | undefined;

export const handOverMadeUp = (values: MadeUpTyped | undefined) => {
  typed = values;
};

export const madeUpTypedFor = (id: string) => (typed?.id === id ? typed : undefined);

/**
 * What a tab would have kept before a reload or a sign-in. Nothing keeps it yet, so the address asks for it:
 * `?madeUp=unknown`, `unknown-changed` and `unknown-lost` (an operation without a result, and what "Try again" finds),
 * `expired`, `draft`, `draft-no-right` (a restored draft after the right to read was lost) and `held-unread`.
 * `&action=other` takes the second action of a panel: cancel, take out of use, delete.
 *
 * Each export asks `import.meta.env.DEV` itself, so that a build leaves the made-up values out.
 */
const asked = () => (import.meta.env.DEV ? new URLSearchParams(window.location.search) : undefined);

export type MadeUpOutcome = 'done' | 'changed' | 'lost';

const OUTCOMES: Record<string, MadeUpOutcome> = { unknown: 'done', 'unknown-changed': 'changed', 'unknown-lost': 'lost' };

/** The operation without a result: `outcome` is what "Try again" finds. */
export function madeUpUnfinished() {
  if (!import.meta.env.DEV) {
    return undefined;
  }
  const scenario = asked()?.get('madeUp') ?? '';
  const second = asked()?.get('action') === 'other';
  if (scenario === 'expired') {
    return { expired: true as const, second };
  }
  const outcome = OUTCOMES[scenario];

  return outcome ? { expired: false as const, outcome, second } : undefined;
}

export const madeUpHeldUnread = () => import.meta.env.DEV && asked()?.get('madeUp') === 'held-unread';

export const madeUpRightLost = () => import.meta.env.DEV && asked()?.get('madeUp') === 'draft-no-right';

/** A draft is there after a reload also while its operation has no result. The second action of a panel has none. */
const keptDraft = () => {
  const scenario = asked()?.get('madeUp');

  if (asked()?.get('action') === 'other') {
    return false;
  }

  return scenario === 'draft' || scenario === 'draft-no-right' || (scenario ?? '') in OUTCOMES;
};

const LONG_NAME = 'Apartment with a terrace and a view of the sea, second floor, east wing 101';

const typedName = (name: string) => (asked()?.has('long') ? LONG_NAME : name);

export const madeUpRoomDraft = () =>
  import.meta.env.DEV && keptDraft() ? { name: typedName('Oak'), capacity: 4 } : undefined;

export const madeUpHotelDraft = () => (import.meta.env.DEV && keptDraft() ? typedName('Grand Baltic') : undefined);

/** Three nights, some way ahead. */
export const madeUpDaysDraft = () => {
  if (!import.meta.env.DEV || !keptDraft()) {
    return null;
  }
  const arrival = today(getLocalTimeZone()).add({ days: 16 });

  return { arrival, departure: arrival.add({ days: 3 }) };
};
