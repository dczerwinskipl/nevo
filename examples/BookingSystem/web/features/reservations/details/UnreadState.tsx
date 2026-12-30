import { Alert } from '@nevo/ui';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';

import { RetryButton } from '../../../shared/panel/RetryButton';

/**
 * In the place of the state after an action that is done, while the present state could not be read. It takes the focus,
 * because the button of the action is gone. Not `takesFocus`: it is drawn again after its own "Try again".
 */
export function UnreadState({
  onRetry,
  room,
  takesFocus = true,
}: {
  onRetry: () => void;
  room?: string;
  takesFocus?: boolean;
}) {
  const { t } = useTranslation();
  const block = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!takesFocus) {
      return;
    }
    // After the panel has opened and Nevo UI has tried its own focus. Not from its button, when the user is there first.
    const timer = setTimeout(() => {
      if (!block.current?.contains(document.activeElement)) {
        block.current?.focus();
      }
    }, 300);

    return () => clearTimeout(timer);
  }, []);

  return (
    <div data-panel-state ref={block} tabIndex={-1}>
      <Alert
        actions={<RetryButton onRetry={onRetry} />}
        role="alert"
        className="break-words"
        title={room ? t('reservations.held', { room }) : t('done.unread')}
        tone="attention"
      >
        {room ? t('reservations.heldHint') : null}
      </Alert>
    </div>
  );
}
