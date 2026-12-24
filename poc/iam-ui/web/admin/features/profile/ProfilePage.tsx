import { KeySquare, ShieldCheck, UserRound } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { applicationOf } from '../../made-up';
import { Avatar } from '../../shared/Avatar';
import { Page } from '../../shared/Page';
import { Act, Entry, Heading, ScopeText, Section, Sections } from '../../shared/Section';
import { useFormat } from '../../shared/format';
import { currentProfile } from '../../shared/profile';
import { authority } from '../../shared/session';
import { mergeHeld } from '../users/access/held';

/** The one page everybody can open: who am I here, how do I sign in and what may I do. */
export function ProfilePage() {
  const { t } = useTranslation();
  const format = useFormat();
  const { email, mfaEnabled, permissions, userName } = currentProfile();
  const held = mergeHeld(
    permissions,
    ({ permission }) => permission,
    ({ permission, scope }) => `${permission} ${JSON.stringify(scope)}`,
  )
    .map(({ scope, sources }) => ({
      ...sources[0]!,
      scope,
      application: applicationOf(sources[0]!),
      name: format.permission(sources[0]!),
    }))
    .sort((a, b) => a.application.localeCompare(b.application) || a.name.localeCompare(b.name));

  return (
    <Page contentClassName="py-6" header={{ as: 'span', icon: UserRound, title: t('profile.title') }}>
      <div className="grid grid-cols-1 gap-8">
        <Heading lead={<Avatar name={userName} size="lg" />} name={userName} summary={email} />
        <Sections>
          <Section title={t('signInMethods')}>
            <Entry
              action={
                mfaEnabled ? undefined : (
                  // A page of IAM, like every step of a sign-in. It leads back to the console.
                  <Act onClick={() => location.assign(`${authority}/Account/Mfa`)}>
                    {t('profile.setUpMfa')}
                  </Act>
                )
              }
              detail={t(mfaEnabled ? 'mfa.app' : 'mfa.none')}
              icon={ShieldCheck}
              title="MFA"
            />
          </Section>
          <Section empty={held.length === 0 && t('profile.noPermissions')} title={t('profile.permissions')}>
            {held.map((item) => (
              <Entry
                detail={<ScopeText scope={item.scope} />}
                icon={KeySquare}
                key={`${item.permission} ${JSON.stringify(item.scope)}`}
                note={item.application}
                title={item.name}
              />
            ))}
          </Section>
        </Sections>
      </div>
    </Page>
  );
}
