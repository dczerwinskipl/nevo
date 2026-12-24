import { AppBackground, LanguageMenu, WorkspaceSurface } from '@nevo/ui';
import type { ReactNode } from 'react';

import { useLanguageChoice } from '../../shared/useLanguageChoice';
import type { Brand } from '../contract';
import { BrandLogo } from './BrandLogo';

/**
 * The card hangs from one top line, where a sign-in card is centred on any screen height, so the
 * logo, the title and the first field do not move between steps.
 */
export function AuthFrame({ brand, children }: { brand: Brand; children: ReactNode }) {
  return (
    <AppBackground
      brandPrimary={brand.color}
      className="flex min-h-dvh flex-col items-center px-4 pt-6 pb-10 sm:pt-[max(2rem,calc(50vh-19rem))]"
    >
      <div className="flex w-full max-w-106 items-center justify-between gap-4 pb-6 sm:px-8">
        <BrandLogo brand={brand} />
        <div className="-mr-2.5 shrink-0">
          <LanguageMenu {...useLanguageChoice()} />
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
