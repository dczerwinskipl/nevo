import { Alert, Button } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

export function RoomsUnreadable({ onRetry }: { onRetry: () => void }) {
  const { t } = useTranslation();

  return (
    <Alert
      actions={
        <Button size="sm" variant="secondary" onClick={onRetry}>
          {t('retry')}
        </Button>
      }
      role="alert"
      title={t('reservations.cannotCheck')}
      tone="danger"
    >
      {t('reservations.stillAvailable')}
    </Alert>
  );
}
