import { Field, Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@nevo/ui';

export function Choice({
  label,
  onChange,
  options,
  placeholder,
  value,
}: {
  label: string;
  onChange: (value: string) => void;
  options: readonly (readonly [value: string, label: string])[];
  placeholder?: string;
  value: string;
}) {
  return (
    <Field>
      <Field.Label>{label}</Field.Label>
      <Select value={value} onValueChange={onChange}>
        <SelectTrigger>
          <SelectValue placeholder={placeholder} />
        </SelectTrigger>
        <SelectContent>
          {options.map(([id, name]) => (
            <SelectItem key={id} value={id}>
              {name}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    </Field>
  );
}
