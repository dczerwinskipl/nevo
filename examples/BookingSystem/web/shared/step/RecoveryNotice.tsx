import { Alert, Button, Spinner } from '@nevo/ui';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';

import { focusState } from '../panel/focusState';
import type { StepRecovery } from './useRecovery';

/**
 * At the top of a panel: an earlier operation whose result is not known, can no longer be found out, or was done and
 * changed since. `action`: the label of the button that started it.
 */
export function RecoveryNotice({ action, of }: { action: string; of: StepRecovery }) {
  const { t } = useTranslation();
  const { recovery, running, dismiss, tryAgain } = of;
  const ref = useRef<HTMLDivElement>(null);
  const kind = recovery?.kind;
  const former = useRef(kind);

  // The pressed button has gone with its message: the panel takes the focus.
  useEffect(() => {
    if (former.current === kind) {
      return;
    }
    former.current = kind;
    if (ref.current && (!document.activeElement || document.activeElement === document.body)) {
      focusState(ref.current);
    }
  }, [kind]);

  // Alone it is a button like any other; beside "Try again" it is the lesser one.
  const close = (variant: 'secondary' | 'ghost') => (
    <Button onClick={dismiss} size="sm" variant={variant}>
      {t('dismiss')}
    </Button>
  );

  return (
    <div className="contents" ref={ref}>
      {!recovery ? null : recovery.kind === 'changed' ? (
        <Alert className="break-words" role="alert" title={t('recovery.changedSince')} tone="info" />
      ) : recovery.kind === 'expired' ? (
        <Alert
          actions={close('secondary')}
          className="break-words"
          role="alert"
          title={t('recovery.expired', { action })}
          tone="attention"
        >
          {t('recovery.present')}
        </Alert>
      ) : (
        <Alert
          actions={
            <div className="flex flex-wrap gap-2">
              <Button
                // Not `disabled` while it runs: the button would lose the focus.
                aria-disabled={running || undefined}
                onClick={() => !running && tryAgain()}
                size="sm"
                variant="secondary"
              >
                {running ? (
                  <span className="inline-flex items-center gap-2">
                    <Spinner aria-hidden className="text-current" size="sm" />
                    {t('recovery.trying')}
                  </span>
                ) : (
                  t('retry')
                )}
              </Button>
              {running ? null : close('ghost')}
            </div>
          }
          className="break-words"
          role="alert"
          title={t('recovery.unknown', { action })}
          tone="attention"
        >
          {t(recovery.again ? 'recovery.stillUnknown' : 'recovery.safe')}
        </Alert>
      )}
    </div>
  );
}
