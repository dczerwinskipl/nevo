import { Typography } from '@nevo/ui';
import type { ReactNode } from 'react';

/** The number hangs in its own column, everything of the step starts on one edge. */
export function NumberedStep({
  children,
  number,
  title,
}: {
  children: ReactNode;
  number: number;
  title: string;
}) {
  return (
    <li className="grid grid-cols-[1rem_minmax(0,1fr)] gap-x-3 gap-y-3">
      <Typography className="text-content-secondary" variant="title-sm">
        {number}
      </Typography>
      <Typography as="h2" variant="title-sm">
        {title}
      </Typography>
      <div className="col-start-2 grid min-w-0 gap-4">{children}</div>
    </li>
  );
}
