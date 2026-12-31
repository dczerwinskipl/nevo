import { Alert, DescriptionList } from '@nevo/ui';

/**
 * A draft that cannot be saved, and nothing of the entity may be shown beside it: why, and only what the user entered.
 */
export function KeptEntries({
  title,
  hint,
  entries,
}: {
  title: string;
  hint: string;
  entries: readonly (readonly [label: string, value: string | number])[];
}) {
  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
      <Alert className="break-words" role="alert" title={title} tone="attention">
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
