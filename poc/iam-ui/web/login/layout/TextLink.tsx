import { Link, Typography, linkVariants } from '@nevo/ui';
import type { ReactNode } from 'react';

export const TextLink = ({ children, href }: { children: ReactNode; href?: string }) => (
  <Typography as="div" variant="body-sm">
    <Link href={href}>{children}</Link>
  </Typography>
);

/** Another view of the same step, so a button with the look of the links around it. */
export const SwitchView = ({ children, onPress }: { children: ReactNode; onPress: () => void }) => (
  <Typography as="div" variant="body-sm">
    <button className={linkVariants()} type="button" onClick={onPress}>
      {children}
    </button>
  </Typography>
);
