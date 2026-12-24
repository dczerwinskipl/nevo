import { may } from '../../../shared/rights';

/** The columns that need more than the right to see the accounts. */
export const shows = { roles: () => may('access', 'roles'), events: () => may('events') };

/** For `--user-columns` on the list. */
export const widths = () =>
  ['minmax(0,1fr)', shows.roles() && '9rem', shows.events() && '8.5rem', '5rem', '7rem']
    .filter(Boolean)
    .join(' ');

export const columns = '@min-[48rem]/page:grid-cols-(--user-columns) @min-[48rem]/page:items-center';
