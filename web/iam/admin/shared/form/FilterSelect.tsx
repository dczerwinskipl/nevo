import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@nevo/ui';

/** A choice above a list. It has no visible label: the chosen option says enough. */
export function FilterSelect<Key extends string>({
  label,
  onChange,
  options,
  value,
}: {
  label: string;
  onChange: (key: Key) => void;
  options: readonly (readonly [key: Key, name: string])[];
  value: Key;
}) {
  return (
    <Select value={value} onValueChange={(next) => onChange(next as Key)}>
      <SelectTrigger aria-label={label}>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        {options.map(([key, name]) => (
          <SelectItem key={key} value={key}>
            {name}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  );
}
