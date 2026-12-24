import { Typography } from '@nevo/ui';
import type { ReactNode } from 'react';

/** The title, one sentence and the content of a page. */
export function Step({
  children,
  description,
  title,
}: {
  children: ReactNode;
  description: string;
  title: string;
}) {
  return (
    <div className="grid gap-6">
      <div className="grid gap-2">
        <Typography as="h1" variant="title-lg">
          {title}
        </Typography>
        <Typography className="text-content-secondary" variant="body-md">
          {description}
        </Typography>
      </div>
      {children}
    </div>
  );
}

export const Quiet = ({ children }: { children: ReactNode }) => (
  <Typography className="text-content-secondary" variant="body-sm">
    {children}
  </Typography>
);
