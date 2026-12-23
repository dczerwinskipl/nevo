import { AppBackground, WorkspaceSurface } from '@nevo/ui';
import type { ReactNode } from 'react';

import { StandaloneLocaleMenu } from '../shared/from-specflow/LocaleMenu';
import { defaultNevoBrand } from '../shared/from-specflow/NevoBrandLogo';
import { ProductLogo } from '../shared/ProductLogo';

/**
 * The card hangs from one top line, where a sign-in card is centred on any screen height, so the
 * logo, the title and the first field do not move between steps.
 */
export function AuthFrame({ children, product }: { children: ReactNode; product: string }) {
  return (
    <AppBackground
      brandPrimary={defaultNevoBrand.coreColor}
      className="flex min-h-dvh flex-col items-center px-4 pt-6 pb-10 sm:pt-[max(2rem,calc(50vh-19rem))]"
    >
      <div className="flex w-full max-w-106 items-center justify-between pb-6 sm:px-8">
        <ProductLogo name={product} size="lg" />
        <div className="-mr-2.5">
          <StandaloneLocaleMenu />
        </div>
      </div>
      <WorkspaceSurface
        as="main"
        className="w-full max-w-106 rounded-surface border border-workspace-edge p-6 sm:p-8"
      >
        {children}
      </WorkspaceSurface>
    </AppBackground>
  );
}
