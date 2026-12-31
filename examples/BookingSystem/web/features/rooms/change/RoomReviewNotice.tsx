import { useTranslation } from 'react-i18next';

import { ReviewAlert } from '../../../shared/panel/ReviewAlert';

/** What the user is told above the button when the room is not what they have seen. */
export function RoomReviewNotice({
  kind,
  action,
  differs,
  typed,
  onDiscard,
}: {
  kind: 'changed' | 'added' | 'gone';
  action: 'save' | 'take';
  /** A field holds something else than the present value. */
  differs: boolean;
  /** The user has entered something. */
  typed: boolean;
  onDiscard: () => void;
}) {
  const { t } = useTranslation();

  if (kind === 'gone') {
    return <ReviewAlert hint={typed ? t('review.kept') : undefined} title={t('rooms.gone')} tone="danger" />;
  }
  if (action === 'take') {
    return <ReviewAlert hint={t('review.confirmAgain')} title={t('rooms.changed')} />;
  }
  const added = kind === 'added';
  const hint = !differs
    ? t('review.same')
    : added
      ? t('review.added', { action: t('rooms.save') })
      : t('review.compare');

  return (
    <ReviewAlert
      hint={hint}
      onDiscard={differs ? onDiscard : undefined}
      title={t(added ? 'rooms.addedAlready' : 'rooms.changed')}
    />
  );
}
