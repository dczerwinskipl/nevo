import { useTheme } from '@nevo/ui';

import { ProductLogo } from '../../shared/ProductLogo';
import type { Brand } from '../contract';

/** The host's logo file; without one its name, which for the default brand is the Nevo logo. */
export function BrandLogo({ brand }: { brand: Brand }) {
  const { resolvedTheme } = useTheme();

  return brand.logo ? (
    <img
      alt={brand.name}
      className="h-8 min-w-0 max-w-60 object-contain object-left"
      src={brand.logo[resolvedTheme]}
    />
  ) : (
    <ProductLogo name={brand.name} size="lg" />
  );
}
