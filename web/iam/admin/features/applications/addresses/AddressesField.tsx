import { Field, TextArea } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

export function AddressesField({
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
