import { Field, TextArea } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

export const lines = (text: string) =>
  text
    .split('\n')
    .map((line) => line.trim())
    .filter(Boolean);

export const areAddresses = (addresses: string[]) => addresses.every((address) => URL.canParse(address));

export function Addresses({
  label,
  onChange,
  placeholder,
  value,
}: {
  label: string;
  onChange: (value: string) => void;
  placeholder?: string;
  value: string;
}) {
  const { t } = useTranslation();

  return (
    <Field>
      <Field.Label>{label}</Field.Label>
      <TextArea
        autoCapitalize="none"
        placeholder={placeholder}
        rows={3}
        spellCheck={false}
        value={value}
        onChange={(event) => onChange(event.target.value)}
      />
      <Field.Description>{t('addresses.hint')}</Field.Description>
    </Field>
  );
}
