import { Alert, Button } from '@nevo/ui';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';

/**
 * In the place of the state after an action that is done, while the present state could not be read. It takes the focus,
 * because the button of the action is gone.
 */
export function UnreadState({ onRetry, room }: { onRetry: () => void; room?: string }) {
  const { t } = useTranslation();
  const block = useRef<HTMLDivElement>(null);
  useEffect(() => {
    // After the panel has opened and Nevo UI has tried its own focus.
    const timer = setTimeout(() => block.current?.focus(), 300);

    return () => clearTimeout(timer);
  }, []);

  return (
    <div data-panel-state ref={block} tabIndex={-1}>
      <Alert
        actions={
          <Button onClick={onRetry} size="sm" variant="secondary">
            {t('retry')}
          </Button>
        }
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
