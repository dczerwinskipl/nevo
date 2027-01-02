import { Alert } from '@nevo/ui';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { RetryButton } from '../../../shared/panel/RetryButton';

/**
 * In the place of the state after an action that is done, while the present state could not be read. It takes the focus,
 * because the button of the action is gone. Not `takesFocus`: it is drawn again after its own "Try again".
 */
export function UnreadState({
  onRetry,
  room,
  held = room !== undefined,
  takesFocus = true,
}: {
  onRetry: () => void;
  room?: string;
  /** A new reservation that is held. Without `room` its name is not known, as after a reload. */
  held?: boolean;
  takesFocus?: boolean;
}) {
  const { t } = useTranslation();
  const block = useRef<HTMLDivElement>(null);
  // As it was when the message appeared: a later change does not move the focus.
  const [focuses] = useState(takesFocus);
  useEffect(() => {
    if (!focuses) {
      return;
    }
    // After the panel has opened and Nevo UI has tried its own focus. Not from its button, when the user is there first.
    const timer = setTimeout(() => {
      if (!block.current?.contains(document.activeElement)) {
        block.current?.focus();
      }
    }, 300);

    return () => clearTimeout(timer);
  }, [focuses]);

  return (
    <div data-panel-state ref={block} tabIndex={-1}>
      <Alert
        actions={<RetryButton onRetry={onRetry} />}
        role="alert"
        className="break-words"
        title={room ? t('reservations.held', { room }) : t(held ? 'reservations.heldNoRoom' : 'done.unread')}
        tone="attention"
      >
        {held ? t('reservations.heldHint') : null}
      </Alert>
    </div>
  );
}
