import { Alert } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { reasonOf, statusOf } from '../api/http';

/** The API explains a refusal in English and has no codes, so the common ones are known by their text. */
const reasons = [
  [/^The redirect URI/, 'error.redirect'],
  [/is already registered\.$/, 'error.taken'],
  [/^Username '.*' is already taken\./, 'error.userNameTaken'],
  [/^Username '.*' is invalid/, 'error.userNameInvalid'],
  [/^(Email '.*' is invalid|An account needs a user name and an email)/, 'error.accountData'],
] as const;

/** Why the change that was asked for was not made. */
export function ActionError({ error, title }: { error: Error | null; title?: string }) {
  const { t } = useTranslation();
  const reason = error ? reasonOf(error) : '';
  const known = reasons.find(([text]) => text.test(reason))?.[1];

  return error ? (
    <Alert role="alert" title={title ?? t('error.action')} tone="danger">
      {statusOf(error) === 403 ? t('error.forbiddenHint') : known ? t(known) : reason}
    </Alert>
  ) : null;
}
