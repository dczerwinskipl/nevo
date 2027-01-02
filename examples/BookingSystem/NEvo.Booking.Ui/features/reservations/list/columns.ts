/** From this width of the list the row has columns, below it lines. */
export const COLUMNS: Record<'days' | 'waiting', string> = {
  days: '@[38rem]:grid-cols-[8.5rem_7.5rem_4rem_minmax(0,1fr)_minmax(0,2fr)]',
  waiting: '@[38rem]:grid-cols-[11rem_7rem_7rem_3rem_minmax(0,1fr)]',
};
export const LINES = 'grid grid-cols-[7.5rem_minmax(0,1fr)] gap-x-2 @[38rem]:gap-x-3';
export const WIDE = 'hidden @[38rem]:block';
export const NARROW = '@[38rem]:hidden';
