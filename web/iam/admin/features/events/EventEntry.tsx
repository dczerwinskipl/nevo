import { useTranslation } from 'react-i18next';

import { Entry, When } from '../../shared/page/Section';
import { named, useFormat } from '../../shared/format';
import type { AuditEntry } from './read-model';
import { iconOf } from './icons';
import { useAbout } from './useAbout';
import { problem } from './rules';

/** One event among the facts of one user. */
export function EventEntry({ entry }: { entry: AuditEntry }) {
  const { t } = useTranslation();
  const format = useFormat();
  const about = useAbout();

  return (
    <Entry
      action={<When>{format.at(entry.recordedAt)}</When>}
      attention={problem.test(entry.action)}
      detail={about(entry).join(', ')}
      icon={iconOf(entry.action)}
      title={named(t, 'event', entry.action, entry.action)}
    />
  );
}
