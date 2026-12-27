import { Alert, Button } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import type { Failure } from './useHotelChange';

/** The message above the button of an action on a hotel. */
export function HotelFailure({
  failure,
  onRead,
}: {
  failure: Failure;
  /** Reads the list again, without repeating the action. */
  onRead: () => void;
}) {
  const { t } = useTranslation();
  const failed = {
    title: t(failure.action === 'delete' ? 'hotels.deleteFailed' : 'hotels.saveFailed'),
    hint: t('hotels.tryAgain'),
  };
  const texts: Record<Failure['kind'], { title: string; hint?: string }> = {
    failed,
    changed: failed,
    // These two stand at the field.
    empty: failed,
    long: failed,
    named: { title: t('hotels.alreadyNamed') },
    'has-rooms': { title: t('hotels.hasRooms.title'), hint: t('hotels.hasRooms.hint') },
    gone: { title: t('hotels.gone') },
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
