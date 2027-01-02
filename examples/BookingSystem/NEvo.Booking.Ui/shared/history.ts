/** What an address carries in the history besides itself. Declared once, here. */
declare module '@tanstack/react-router' {
  interface HistoryState {
    /** The reservation whose panel "Change dates" was opened from, so that it goes back in the history. */
    fromPanel?: string;
  }
}

export {};
