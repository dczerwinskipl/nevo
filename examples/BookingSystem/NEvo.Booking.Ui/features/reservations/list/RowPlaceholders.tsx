import { Skeleton } from '@nevo/ui';

/** Grey lines in place of the rows of a list. */
export const RowPlaceholders = () => (
  <>
    {[0, 1, 2, 3, 4].map((row) => (
      <Skeleton className="h-11" data-row-placeholder key={row} />
    ))}
  </>
);
