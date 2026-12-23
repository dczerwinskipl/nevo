/** Copied from SpecFlow `app/StandaloneScreenLayout.tsx`: the logo and the language menu around a card. */
import { StandaloneShell, Typography } from '@nevo/ui';
import type { ReactNode } from 'react';

import { ProductLogo } from '../ProductLogo';
import { StandaloneLocaleMenu } from './LocaleMenu';
import { defaultNevoBrand } from './NevoBrandLogo';

export function ProductStandaloneShell({
  children,
  product,
}: {
  readonly children: ReactNode;
  readonly product: string;
}) {
  const header = (size: 'sm' | 'lg') => (
    <>
      <ProductLogo name={product} size={size} />
      <StandaloneLocaleMenu />
    </>
  );

  return (
    <StandaloneShell
      brandPrimary={defaultNevoBrand.coreColor}
      desktopHeader={header('lg')}
      mobileHeader={header('sm')}
    >
      {children}
    </StandaloneShell>
  );
}

export function StandaloneScreenHeader({
  title,
  description,
}: {
  readonly title: string;
  readonly description: string;
}) {
  return (
    <div className="grid gap-2">
      <Typography as="h1" variant="title-lg">
        {title}
      </Typography>
      <Typography className="text-content-secondary" variant="body-md">
        {description}
      </Typography>
    </div>
  );
}
