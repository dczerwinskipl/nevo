import { Typography } from '@nevo/ui';
import { defaultNevoBrand, NevoBrandLogo } from '@nevo/ui/brand';

/** The Nevo logo for "nevo <product>"; a host with a name of its own gets that name as text. */
export function ProductLogo({ name, size }: { name: string; size?: 'sm' | 'md' | 'lg' }) {
  return name.startsWith('nevo ') ? (
    <NevoBrandLogo {...defaultNevoBrand} product={name.slice('nevo '.length)} size={size} type="horizontal" />
  ) : (
    <Typography as="span" variant="title-md">
      {name}
    </Typography>
  );
}
