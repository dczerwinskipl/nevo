import { KeyRound, LogOut, ShieldCheck } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { Act, Entry, Section, Sections } from '../../../shared/page/Section';
import { useFormat } from '../../../shared/format';
import { may } from '../../../shared/rights';
import { actionsFor, type UserAction } from '../action/actions';
import { needsPassword } from '../status';
import type { User } from '../read-model';

export function CredentialsTab({ onAction, user }: { onAction: (action: UserAction) => void; user: User }) {
  const { t } = useTranslation();
  const format = useFormat();
  const available = actionsFor(user);

  return (
    <Sections>
      <Section title={t('signInMethods')}>
        <Entry
          action={
            available.includes('reset-password') ? (
              <Act onClick={() => onAction('reset-password')}>
                {t(needsPassword(user) ? 'sendAgain' : 'reset')}
              </Act>
            ) : undefined
          }
          detail={
            user.passwordSetAt
              ? t('password.set', { when: format.day(user.passwordSetAt) })
              : may('events')
                ? t('password.unset')
                : undefined
          }
          icon={KeyRound}
          title={t('password.title')}
        />
        <Entry
          action={
            available.includes('reset-mfa') ? (
              <Act onClick={() => onAction('reset-mfa')}>{t('reset')}</Act>
            ) : undefined
          }
          detail={t(user.mfa ? 'mfa.app' : 'mfa.none')}
          icon={ShieldCheck}
          title="MFA"
        />
      </Section>
      {available.includes('revoke-sessions') ? (
        <Section title={t('sessions.title')}>
          <Entry
            action={<Act onClick={() => onAction('revoke-sessions')}>{t('sessions.end')}</Act>}
            detail={t('sessions.description')}
            icon={LogOut}
            title={t('sessions.all')}
          />
        </Section>
      ) : null}
    </Sections>
  );
}
