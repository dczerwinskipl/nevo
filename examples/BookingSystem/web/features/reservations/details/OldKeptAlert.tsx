import { Alert } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

/** After "Reserve again": the new reservation is made, and the former one could not be cancelled. */
export function OldKeptAlert() {
  const { t } = useTranslation();

  return <Alert role="alert" title={t('reservation.oldKept')} tone="attention" />;
}
