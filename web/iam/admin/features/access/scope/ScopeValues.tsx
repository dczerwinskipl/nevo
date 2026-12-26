import { ComboboxItem, Field, MultiSelect } from '@nevo/ui';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { usePickerLabels } from '../../../shared/form/usePickerLabels';

/** IAM has no list of companies, so the values already in use are suggested and a new one can be typed. */
export function ScopeValues({
  known,
  label,
  onChange,
  values,
}: {
  known: string[];
  label: string;
  onChange: (values: string[]) => void;
  values: string[];
}) {
  const { t } = useTranslation();
  const labels = usePickerLabels();
  const [typed, setTyped] = useState('');
  const text = typed.trim();
  const options = [...new Set([...known, ...values])];
  const unknown = known.length ? values.filter((value) => !known.includes(value)) : [];

  return (
    <Field>
      <MultiSelect
        aria-label={label}
        labels={labels}
        placeholder={t('scope.placeholder')}
        value={values}
        onInputChange={setTyped}
        onValueChange={onChange}
      >
        {options.map((value) => (
          <ComboboxItem key={value} value={value}>
            {value}
          </ComboboxItem>
        ))}
        {text && !options.includes(text) ? (
          <ComboboxItem key={text} textValue={text} value={text}>
            {t('scope.new', { value: text })}
          </ComboboxItem>
        ) : null}
      </MultiSelect>
      {unknown.length ? (
        <Field.Description>{t('scope.unknown', { values: unknown.join(', ') })}</Field.Description>
      ) : null}
    </Field>
  );
}
