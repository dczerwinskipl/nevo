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
  kind: 'changed' | 'added';
  action: 'save' | 'take';
  /** A field holds something else than the present value. */
  differs: boolean;
  /** The user has entered something. */
  typed: boolean;
  onDiscard: () => void;
}) {
  const { t } = useTranslation();
  const title = t(kind === 'added' ? 'rooms.addedAlready' : 'rooms.changed');
  const discard = typed && differs ? onDiscard : undefined;
  // Without an entry there is nothing to compare: also a panel that was built again has none.
  if (action === 'take' || !typed) {
    return <ReviewAlert hint={t('review.confirmAgain')} onDiscard={discard} title={title} />;
  }
  const hint = !differs
    ? t('review.same')
    : kind === 'added'
      ? t('review.added', { action: t('rooms.save') })
      : t('review.compare');

  return <ReviewAlert hint={hint} onDiscard={discard} title={title} />;
}
