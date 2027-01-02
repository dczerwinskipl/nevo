import { Alert, DescriptionList } from '@nevo/ui';
import type { ReactNode } from 'react';

/**
 * A draft that cannot be saved, and nothing of the entity may be shown beside it: why, and only what the user entered.
 */
export function KeptEntries({
  title,
  hint,
  entries,
  actions,
}: {
  title: string;
  hint: string;
  entries: readonly (readonly [label: string, value: string | number])[];
  actions?: ReactNode;
}) {
  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
      <Alert actions={actions} className="break-words" role="alert" title={title} tone="attention">
        {hint}
      </Alert>
      <DescriptionList>
        {entries.map(([label, value]) => (
          <DescriptionList.Item key={label}>
            <DescriptionList.Term>{label}</DescriptionList.Term>
            <DescriptionList.Detail className="break-words" emphasis="primary">
              {value}
            </DescriptionList.Detail>
          </DescriptionList.Item>
        ))}
      </DescriptionList>
    </div>
  );
}
