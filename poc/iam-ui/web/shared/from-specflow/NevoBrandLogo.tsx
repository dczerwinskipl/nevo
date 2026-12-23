/** Copied from SpecFlow `brand/nevo/NevoBrandLogo.tsx`: the horizontal type, without Figma metadata. */
import { cn } from '@nevo/ui';

import { NevoMark } from './NevoMark';
import { deriveNevoMarkPalette } from './palette';

export const defaultNevoBrand = {
  brand: 'nevo',
  coreColor: '#2b6bff',
  secondaryColor: '#21d7e8',
} as const;

const palette = deriveNevoMarkPalette(defaultNevoBrand);
const markSizes = { sm: 20, md: 28, lg: 42 } as const;
const gapClasses = { sm: 'gap-2', md: 'gap-1.5', lg: 'gap-2' } as const;
const wordmarkClasses = {
  sm: 'text-[0.9375rem] leading-none',
  md: 'text-base leading-none',
  lg: 'text-2xl leading-none',
} as const;
const productWeightClasses = { sm: 'font-medium', md: 'font-medium', lg: 'font-normal' } as const;

export function NevoBrandLogo({
  product,
  size = 'md',
}: {
  readonly product: string;
  readonly size?: keyof typeof markSizes;
}) {
  return (
    <span
      className={cn(
        'inline-flex w-fit shrink-0 flex-row items-center text-content-primary',
        gapClasses[size],
      )}
    >
      <NevoMark palette={palette} size={markSizes[size]} />
      <span className={cn('whitespace-nowrap tracking-normal', wordmarkClasses[size])}>
        <strong
          className="font-black"
          style={{ fontFamily: '"Arial Rounded MT Bold", ui-rounded, "Trebuchet MS", sans-serif' }}
        >
          {defaultNevoBrand.brand}
        </strong>{' '}
        <span
          className={productWeightClasses[size]}
          style={{
            color: palette.ribbonMid,
            fontFamily: '"Segoe UI Variable Display", "Aptos Display", Inter, sans-serif',
          }}
        >
          {product}
        </span>
      </span>
    </span>
  );
}
