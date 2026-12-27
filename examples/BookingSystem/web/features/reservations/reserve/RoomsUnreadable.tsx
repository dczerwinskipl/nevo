import { Alert, Button } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

/** Why no free room is shown: the rooms cannot be read now, or the right to read them was taken away. */
export function RoomsUnreadable({ forbidden, onRetry }: { forbidden: boolean; onRetry: () => void }) {
  const { t } = useTranslation();

  return (
    <Alert
      actions={
        <Button size="sm" variant="secondary" onClick={onRetry}>
          {t('retry')}
        </Button>
      }
      role="alert"
      title={t(forbidden ? 'noLongerAllowed.title' : 'reservations.cannotCheck')}
      tone="danger"
    >
      {t(forbidden ? 'noLongerAllowed.hint' : 'reservations.stillAvailable')}
    </Alert>
  );
}
