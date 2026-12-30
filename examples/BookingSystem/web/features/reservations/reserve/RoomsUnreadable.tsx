import { Alert } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { RetryButton } from '../../../shared/panel/RetryButton';

/** Why no free room is shown: the rooms cannot be read now, or the right to read them was taken away. */
export function RoomsUnreadable({ forbidden, onRetry }: { forbidden: boolean; onRetry: () => void }) {
  const { t } = useTranslation();

  return (
    <Alert
      actions={<RetryButton onRetry={onRetry} />}
      role="alert"
      title={t(forbidden ? 'noLongerAllowed.title' : 'reservations.cannotCheck')}
      tone="danger"
    >
      {t(forbidden ? 'noLongerAllowed.hint' : 'reservations.stillAvailable')}
    </Alert>
  );
}
