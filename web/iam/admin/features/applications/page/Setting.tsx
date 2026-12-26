import { Typography } from '@nevo/ui';
import type { ReactNode } from 'react';

/** One value a developer needs: label, value, copy. */
export const Setting = ({
  action,
  children,
  label,
}: {
  action?: ReactNode;
  children: ReactNode;
  label: string;
}) => (
  <li className="flex min-h-14 min-w-0 items-center gap-3 py-3">
    <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-1 @min-[44rem]/page:grid-cols-[14rem_minmax(0,1fr)]">
      <Typography as="h3" className="text-content-secondary" variant="body-md">
        {label}
      </Typography>
      <Typography as="div" className="[overflow-wrap:anywhere]" variant="body-md">
        {children}
      </Typography>
    </div>
    {action}
  </li>
);
