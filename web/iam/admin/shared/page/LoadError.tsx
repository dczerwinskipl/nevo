import { Alert, Button } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { reasonOf, statusOf } from '../api/http';

export function LoadError({ error, onRetry }: { error: Error; onRetry?: () => unknown }) {
  const { t } = useTranslation();
  const forbidden = statusOf(error) === 403;

  return (
    <Alert
      actions={
        onRetry && !forbidden ? (
          <Button size="sm" variant="secondary" onClick={() => void onRetry()}>
            {t('retry')}
          </Button>
        ) : undefined
      }
      role="alert"
      title={t(forbidden ? 'error.forbidden' : 'error.load')}
      tone="danger"
    >
      {forbidden ? t('error.forbiddenHint') : reasonOf(error)}
    </Alert>
  );
}
