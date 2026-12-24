import { Icon, InputGroup, TextInput } from '@nevo/ui';

export function SearchField({
  label,
  onChange,
  placeholder = label,
  value,
}: {
  label: string;
  onChange: (value: string) => void;
  placeholder?: string;
  value: string;
}) {
  return (
    <InputGroup>
      <InputGroup.Addon>
        <Icon name="search" size="sm" />
      </InputGroup.Addon>
      <TextInput
        aria-label={label}
        placeholder={placeholder}
        value={value}
        onChange={(event) => onChange(event.target.value)}
      />
    </InputGroup>
  );
}
