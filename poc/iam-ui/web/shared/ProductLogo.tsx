import { Typography } from '@nevo/ui';

import { NevoBrandLogo } from './from-specflow/NevoBrandLogo';

/** The Nevo logo for "nevo <product>"; a host with a name of its own gets that name as text. */
export function ProductLogo({ name, size }: { name: string; size?: 'sm' | 'md' | 'lg' }) {
  return name.startsWith('nevo ') ? (
    <NevoBrandLogo product={name.slice('nevo '.length)} size={size} />
  ) : (
    <Typography as="span" variant="title-md">
      {name}
    </Typography>
  );
}
