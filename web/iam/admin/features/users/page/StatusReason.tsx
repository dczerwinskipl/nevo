import { useTranslation } from 'react-i18next';

import { mayHaveExpired } from '../../../made-up';
import { useFormat } from '../../../shared/format';
import { may } from '../../../shared/rights';
import type { User } from '../read-model';

/** Next to the status: since when, and what it waits for. */
export function StatusReason({ user }: { user: User }) {
  const { t } = useTranslation();
  const format = useFormat();
  /** Some time ago, when the log still knows it. */
  const since = (action: string) => {
    const event = user.events.find((entry) => entry.action === action);

    return event && format.ago(event.recordedAt);
  };

  switch (user.status) {
    case 'locked':
      return [since('account.locked-out'), t('reason.locked')].filter(Boolean).join(', ');
    case 'invited':
    case 'reset':
      return user.linkSentAt
        ? t(`reason.${user.status}${mayHaveExpired(user.linkSentAt) ? 'Expired' : ''}`, {
            when: format.ago(user.linkSentAt),
          })
        : t('password.unset');
    case 'inactive':
      return since('account.deactivated');
    case 'active':
      if (!may('events')) {
        return null;
      }

      return user.lastSignIn
        ? t('reason.active', { when: format.ago(user.lastSignIn) })
        : t('reason.neverSignedIn');
  }
}
