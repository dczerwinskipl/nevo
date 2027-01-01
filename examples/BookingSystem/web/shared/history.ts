/** What an address carries in the history besides itself. Declared once, here. */
export interface JustHeld {
  id: string;
  room?: string;
  /** New dates were held, but the reading after it failed. */
  unreadSince?: number;
}

declare module '@tanstack/react-router' {
  interface HistoryState {
    /** The reservation whose panel "Change dates" was opened from, so that it goes back in the history. */
    fromPanel?: string;
    refusal?: 'taken' | 'arrival';
    room?: string;
    justHeld?: JustHeld;
    /** What "Add hotel" hands to the panel of a hotel that was added already. */
    draftName?: string;
  }
}
