import { useTranslation } from 'react-i18next';

import { ReviewAlert } from '../../../shared/panel/ReviewAlert';

const TITLES = {
  changed: 'hotels.changed',
  named: 'hotels.alreadyNamed',
  added: 'hotels.addedAlready',
  gone: 'hotels.gone',
} as const;

/** What the user is told above the button when the hotel is not what they have seen. */
export function HotelReviewNotice({
  kind,
  action,
  differs,
  typed,
  onDiscard,
}: {
  kind: keyof typeof TITLES;
  action: 'save' | 'delete';
  /** The field holds something else than the present name. */
  differs: boolean;
  /** The user has entered something. */
  typed: boolean;
  onDiscard: () => void;
}) {
  const { t } = useTranslation();
  const title = t(TITLES[kind]);

  if (kind === 'gone') {
    return <ReviewAlert hint={typed ? t('review.kept') : undefined} title={title} tone="danger" />;
  }
  if (action === 'delete') {
    return <ReviewAlert hint={t('review.confirmAgain')} title={title} />;
  }
  const hint = !differs
    ? t('review.same')
    : kind === 'added'
      ? t('review.added', { action: t('hotels.save') })
      : t('review.compare');

  return <ReviewAlert hint={hint} onDiscard={differs ? onDiscard : undefined} title={title} />;
}
