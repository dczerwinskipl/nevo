import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { ScrollText } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { Page } from '../../../shared/page/Page';
import { useBack } from '../../../shared/page/useBack';
import { useEvents } from '../read-model';
import { useNames } from '../useNames';
import { EventList } from './EventList';

const route = getRouteApi('/events');

export function EventsPage() {
  const { user } = route.useSearch();

  // The events of one user are a page of their own, with their own filters.
  return user ? <UserEvents key={user} user={user} /> : <AllEvents />;
}

function AllEvents() {
  const { t } = useTranslation();
  const { error, refetch } = useEvents();

  return (
    <Page error={error} header={{ icon: ScrollText, title: t('events') }} onRetry={refetch}>
      <EventList />
    </Page>
  );
}

function UserEvents({ user }: { user: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { error, refetch } = useEvents();
  const name = useNames().user(user);
  const parent = { name, onOpen: () => void navigate({ to: '/users/$userId', params: { userId: user } }) };

  return (
    <Page
      back={useBack(parent)}
      error={error}
      header={{ icon: ScrollText, title: t('eventsOf', { name }) }}
      trail={{
        current: t('events'),
        parents: [{ name: t('users'), onOpen: () => void navigate({ to: '/users' }) }, parent],
      }}
      onRetry={refetch}
    >
      <EventList user={user} />
    </Page>
  );
}
