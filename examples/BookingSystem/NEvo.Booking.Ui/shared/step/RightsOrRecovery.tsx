import { Alert } from '@nevo/ui';

import { RetryButton } from '../panel/RetryButton';
import { RecoveryNotice } from './RecoveryNotice';
import type { StepRecovery } from './useRecovery';

/**
 * Shows the message about an unfinished operation at the top of a panel, or waits with a retry when the user's rights
 * are not known yet (N8): no "Try again" of a write is offered while rights are unknown.
 */
export function RightsOrRecovery({
  rightsUnknown,
  retryRights,
  failedTitle,
  recovery,
}: {
  rightsUnknown: boolean;
  retryRights?: () => void;
  failedTitle: string;
  recovery: StepRecovery;
}) {
  if (rightsUnknown) {
    return (
      <Alert
        actions={retryRights ? <RetryButton onRetry={retryRights} /> : undefined}
        role="alert"
        title={failedTitle}
        tone="danger"
      />
    );
  }

  return <RecoveryNotice of={recovery} />;
}
