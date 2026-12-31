/**
 * MADE-UP DATA, the only file that invents any. It shows what somebody else did while a room or a hotel was open, before
 * the backend gives versions and refuses a conflict. Only in development, and only when the address asks for it with
 * `?madeUp=`; the presses it answers send nothing. The Task that connects rooms and hotels deletes this file.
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
