import { Typography } from '@nevo/ui';

import { HatchingKey } from './TakenHatching';

export function StayKey({
  labels,
  both,
  taken,
}: {
  labels: { presentKey?: string; newKey?: string; takenKey?: string };
  both: boolean;
  taken: boolean;
}) {
  return (
    <div className="flex flex-wrap gap-x-3 text-content-secondary">
      {both && (
        <>
          <Typography as="span" className="mt-2 flex items-center gap-1" variant="body-sm">
            <span className="h-3 w-4 rounded-sm border-x-2 border-content-primary bg-surface-selected" />
            {labels.presentKey}
          </Typography>
          <Typography as="span" className="mt-2 flex items-center gap-1" variant="body-sm">
            <span className="h-3 w-4 rounded-sm bg-action-primary" />
            {labels.newKey}
          </Typography>
        </>
      )}
      {taken && (
        <Typography as="span" className="mt-2 flex items-center gap-1" variant="body-sm">
          <HatchingKey />
          {labels.takenKey}
        </Typography>
      )}
    </div>
  );
}
