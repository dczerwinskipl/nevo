import { Alert, Button } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import type { RoomActionFailure } from './useRoomChange';

/** The message above the button of an action on a room. */
export function RoomFailure({
  failure,
  kept = false,
  onRead,
  onDiscard,
}: {
  failure: RoomActionFailure;
  /** Something is typed that stays readable although it cannot be saved. */
  kept?: boolean;
  /** Reads the room list again without repeating the action. */
  onRead: () => void;
  /** Drops what was typed: offered while it is compared with the present values. */
  onDiscard?: () => void;
}) {
  const { t } = useTranslation();
  const keptHint = kept ? t('review.kept') : undefined;
  const failed = {
    title: t(failure.action === 'take' ? 'rooms.takeFailed' : 'rooms.failedSave'),
    hint: t('rooms.tryAgain'),
  };
  const texts: Record<RoomActionFailure['kind'], { title: string; hint?: string }> = {
    failed,
    changed: failed,
    empty: failed,
    long: failed,
    invalid: failed,
    registered: failed,
    inactive: { title: t('rooms.gone'), hint: keptHint },
    gone: { title: t('rooms.notHere'), hint: keptHint },
    forbidden: { title: t('noLongerAllowed.title'), hint: t('noLongerAllowed.hint') },
    unread: { title: t('done.unread') },
  };
  const { title, hint } = texts[failure.kind];

  return (
    <Alert
      actions={
        failure.kind === 'unread' ? (
          <Button size="sm" variant="secondary" onClick={onRead}>
            {t('retry')}
          </Button>
        ) : onDiscard ? (
          <Button size="sm" variant="secondary" onClick={onDiscard}>
            {t('review.discard')}
          </Button>
        ) : undefined
      }
      role="alert"
      title={title}
      tone={failure.kind === 'unread' ? 'attention' : 'danger'}
    >
      {hint}
    </Alert>
  );
}
