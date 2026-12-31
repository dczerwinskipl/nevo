import type { JustHeld } from './arrivalHandoff';

/** What the features of reservations carry in the history from one address to the next. */
declare module '@tanstack/react-router' {
  interface HistoryState {
    /** The reservation whose panel "Change dates" was opened from, so that it goes back in the history. */
    fromPanel?: string;
    refusal?: 'taken' | 'arrival';
    room?: string;
    justHeld?: JustHeld;
  }
}
