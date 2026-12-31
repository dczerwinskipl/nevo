/**
 * MADE-UP DATA, the only file that invents any. It shows what the backend cannot answer yet: a room that "Add room"
 * finds added already. Only in development, and only when the address asks for it with `?madeUp=`; the press it answers
 * sends nothing. The Task that connects rooms deletes this file.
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
