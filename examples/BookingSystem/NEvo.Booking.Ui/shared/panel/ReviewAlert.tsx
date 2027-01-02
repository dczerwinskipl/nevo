import { Alert, Button } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

/** The message above a button when what was to be changed is not what the user has seen. */
export function ReviewAlert({
  title,
  hint,
  tone = 'attention',
  onDiscard,
}: {
  title: string;
  hint?: string;
  tone?: 'attention' | 'danger';
  /** Offers to drop what was typed and to show the present values. */
  onDiscard?: () => void;
}) {
  const { t } = useTranslation();

  return (
    <Alert
      actions={
        onDiscard ? (
          <Button size="sm" variant="secondary" onClick={onDiscard}>
            {t('review.discard')}
          </Button>
        ) : undefined
      }
      role="alert"
      title={title}
      tone={tone}
    >
      {hint}
    </Alert>
  );
}
