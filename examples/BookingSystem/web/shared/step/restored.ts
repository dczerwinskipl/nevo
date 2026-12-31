import { useState } from 'react';

import { madeUpDaysDraft, madeUpHeldUnread, madeUpHotelDraft, madeUpRightLost, madeUpRoomDraft } from '../made-up';

/** What a tab keeps of each form. MADE-UP: nothing is kept yet; the step store takes this place. */
const DRAFTS = { room: madeUpRoomDraft, hotel: madeUpHotelDraft, dates: madeUpDaysDraft };

type Drafts = { [Form in keyof typeof DRAFTS]: ReturnType<(typeof DRAFTS)[Form]> };
export type Form = keyof Drafts;
/** What an operation of a form was sent with. */
export type SentContents<F extends Form> = NonNullable<Drafts[F]>;

/** The contents an unfinished operation was sent with. MADE-UP: the draft stands for them. */
export const sentContents = <F extends Form>(form: F) => (DRAFTS[form] as () => Drafts[F])() ?? undefined;

/**
 * The draft a form had before a reload or a sign-in, as it was when the form opened. `rightLost`: the user may not read
 * the entity any more, so only what they entered may be shown.
 */
export function useRestoredDraft<Form extends keyof Drafts>(form: Form) {
  const [draft] = useState(DRAFTS[form] as () => Drafts[Form]);

  return { draft, rightLost: Boolean(draft) && madeUpRightLost() };
}

/** The page was reloaded on a reservation that was just held. MADE-UP: nothing keeps the note of it yet. */
export const heldAfterReload = () => madeUpHeldUnread();
