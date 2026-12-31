import { Field } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

/** Under a field: the value saved now, when it is not what is in the field. Inside its `Field`, which names it. */
export function PresentValue({ value, className }: { value?: string | number; className?: string }) {
  const { t } = useTranslation();

  return value === undefined ? null : (
    <Field.Description className={className}>{t('review.presentValue', { value })}</Field.Description>
  );
}
