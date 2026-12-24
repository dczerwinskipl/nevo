import { useNavigate } from '@tanstack/react-router';
import { CalendarPlus, Mail, UserRound } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { Act, Entry, Section, Sections } from '../../shared/Section';
import { useFormat } from '../../shared/format';
import { useMissing } from '../../shared/useMissing';
import { EventEntry } from '../events/EventEntry';
import { isActivity } from '../events/rules';
import type { User } from './data';

export function DetailsTab({ user }: { user: User }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const format = useFormat();
  const missing = useMissing()('missing.here', 'events');
  const activity = user.events.filter(isActivity);
  const created = user.events.find(({ action }) => action === 'account.created');

  return (
    <Sections>
      <Section
        action={
          missing ? undefined : (
            <Act variant="ghost" onClick={() => void navigate({ to: '/events', search: { user: user.id } })}>
              {t('allEvents')}
            </Act>
          )
        }
        empty={missing ?? (activity.length === 0 && t('noActivity'))}
        title={t('recentActivity')}
      >
        {activity.slice(0, 5).map((entry) => (
          <EventEntry entry={entry} key={entry.id} />
        ))}
      </Section>
      <Section title={t('userDetails')}>
        <Entry detail={user.email} fact icon={Mail} title={t('email')} />
        <Entry detail={user.name} fact icon={UserRound} title={t('userName')} />
        {created ? (
          <Entry detail={format.day(created.recordedAt)} fact icon={CalendarPlus} title={t('added')} />
        ) : null}
      </Section>
    </Sections>
  );
}
