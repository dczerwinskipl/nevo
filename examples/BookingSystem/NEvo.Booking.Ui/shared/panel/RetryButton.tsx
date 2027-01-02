import { Button } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { keepFocusAfterRetry } from './keepFocusAfterRetry';

/** "Try again" of a reading in a panel: the focus is not lost when the message goes. */
export function RetryButton({ onRetry }: { onRetry: () => void }) {
  const { t } = useTranslation();

  return (
    <Button
      data-retry
      onClick={(event) => {
        keepFocusAfterRetry(event.currentTarget);
        onRetry();
      }}
      size="sm"
      variant="secondary"
    >
      {t('retry')}
    </Button>
  );
}
