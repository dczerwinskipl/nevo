import { Typography } from '@nevo/ui';
import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { KeySquare } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { AppTile } from '../../../shared/Avatar';
import { DetailPage } from '../../../shared/page/DetailPage';
import { NothingHere } from '../../../shared/page/NothingHere';
import { Heading } from '../../../shared/page/Section';
import { byApplication, useCatalog, usePermissions } from '../../roles/read-model';
import { useUsers } from '../../users/read-model';
import { useAccess } from '../read-model';
import { EffectiveEntry } from './EffectiveEntry';
import { effectiveAccess } from './effective';

const route = getRouteApi('/users/$userId/permissions');

/** What the user can do in the end, only to read: each permission, for whom, and everything it comes from. */
export function EffectivePage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { userId } = route.useParams();
  const { users } = useUsers();
  const access = useAccess(userId);
  const permissions = usePermissions();
  const catalog = useCatalog();
  const user = users.find(({ id }) => id === userId);
  const parent = {
    name: user?.name ?? t('user'),
    crumb: user?.name ?? '…',
    onOpen: () => void navigate({ to: '/users/$userId', params: { userId }, search: { tab: 'access' } }),
  };
  const nothing = { icon: KeySquare, title: t('noAccess') };
  const pending = !access.data || catalog.pending;
  const applications = effectiveAccess(
    access.data?.effectiveGrants ?? [],
    byApplication(permissions.data ?? []),
  );

  return (
    <DetailPage
      content={
        pending ? undefined : (
          <div className="grid grid-cols-1 gap-4">
            <Heading name={t('effectivePermissions')} summary={t('effectiveHint')} />
            {applications.length ? (
              <ul className="m-0 list-none divide-y divide-border-subtle p-0">
                {applications.map(([application, items]) => (
                  <li
                    className="grid grid-cols-1 gap-x-6 gap-y-4 py-5 @min-[44rem]/page:grid-cols-[14rem_minmax(0,1fr)]"
                    key={application}
                  >
                    <div className="flex items-center gap-3 self-start">
                      <AppTile name={application} />
                      <Typography as="h2" variant="title-sm">
                        {application}
                      </Typography>
                    </div>
                    <ul className="m-0 ml-12 grid min-w-0 list-none grid-cols-1 gap-5 p-0 @min-[44rem]/page:ml-0 @min-[44rem]/page:pt-1.5">
                      {items.map((item) => (
                        <EffectiveEntry item={item} key={item.key} />
                      ))}
                    </ul>
                  </li>
                ))}
              </ul>
            ) : (
              <NothingHere {...nothing} parent={parent} />
            )}
          </div>
        )
      }
      error={access.error ?? catalog.error}
      missing={nothing}
      name={t('effectivePermissions')}
      parent={parent}
      pending={pending}
      title={user?.name ?? t('user')}
      onRetry={access.refetch}
    />
  );
}
