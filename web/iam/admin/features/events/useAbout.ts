import { useTranslation } from 'react-i18next';

import { applicationOfClient, signedInTo } from '../../made-up';
import { named } from '../../shared/format';
import type { AuditEntry } from './read-model';
import { useNames } from './useNames';

/** What is worth knowing about an event besides its name. */
export function useAbout() {
  const { t } = useTranslation();
  const names = useNames();

  return (entry: AuditEntry): string[] => {
    const { actor, details, reasonCode, target } = entry;
    const application = signedInTo(entry, names.clients);

    return [
      application && applicationOfClient(application),
      details?.role && names.role(details.role),
      details?.permission && names.permission(details.permission),
      reasonCode && reasonCode !== 'mfa' && named(t, 'reasonCode', reasonCode, reasonCode),
      actor && target && `${actor.kind}:${actor.id}` !== target
        ? t('by', { name: actor.kind === 'user' ? names.user(actor.id) : t('system') })
        : undefined,
    ].filter((part): part is string => Boolean(part));
  };
}
