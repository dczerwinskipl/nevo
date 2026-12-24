import { Button, EmptyState, Icon, type IconGlyph, Typography } from '@nevo/ui';
import { getRouteApi, useNavigate } from '@tanstack/react-router';
import { KeySquare, Shield } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { AppTile } from '../../../shared/Avatar';
import { LoadingRows, Page, useTrail } from '../../../shared/Page';
import { Heading } from '../../../shared/Section';
import { useFormat } from '../../../shared/format';
import { useBack } from '../../../shared/useBack';
import { byApplication, usePermissions } from '../../roles/data';
import { useUsers } from '../data';
import { useAccessNames } from './accessNames';
import { useAccess } from './data';
import { mergeHeld } from './held';

const route = getRouteApi('/users/$userId/permissions');

/** What the user can do in the end, only to read: each permission, for whom, and everything it comes from. */
export function EffectivePage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const { userId } = route.useParams();
  const { users } = useUsers();
  const access = useAccess(userId);
  const permissions = usePermissions();
  const names = useAccessNames();
  const user = users.find(({ id }) => id === userId);
  const toUser = () => void navigate({ to: '/users/$userId', params: { userId }, search: { tab: 'access' } });
  const back = useBack(user?.name ?? t('user'), toUser);
  const trail = useTrail(user?.name ?? '…', toUser, t('effectivePermissions'));
  const effective = mergeHeld(
    access.data?.effectiveGrants ?? [],
    ({ permission }) => permission,
    ({ sourceId }) => sourceId,
  );
  const applications = byApplication(permissions.data ?? [])
    .map(
      ([application, items]) =>
        [
          application,
          items.flatMap(({ permission }) => effective.filter(({ id }) => id === permission)),
        ] as const,
    )
    .filter(([, items]) => items.length > 0);

  return (
    <Page
      back={back}
      contentClassName="py-6"
      error={access.error ?? names.error}
      header={{ as: 'span', identityContent: trail, title: user?.name ?? t('user') }}
      onRetry={access.refetch}
    >
      {!access.data || names.pending ? (
        <LoadingRows />
      ) : (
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
                    {items.map(({ id, scope, sources }) => {
                      const from = [
                        ...mergeHeld(
                          sources.filter(({ roleId }) => roleId),
                          ({ roleId }) => roleId!,
                          ({ sourceId }) => sourceId,
                        ).map((part) => ({ ...part, icon: Shield, name: names.role(part.id) })),
                        ...mergeHeld(
                          sources.filter(({ roleId }) => !roleId),
                          () => id,
                          ({ sourceId }) => sourceId,
                        ).map((part) => ({ ...part, icon: KeySquare, name: t('direct') })),
                      ];

                      return (
                        <li
                          className="grid min-w-0 grid-cols-1 gap-x-6 gap-y-1.5 @min-[44rem]/page:grid-cols-2"
                          key={sources[0]!.sourceId}
                        >
                          <div className="grid min-w-0 content-start gap-0.5">
                            <Typography as="h3" variant="body-md">
                              {names.permission(id)}
                            </Typography>
                            <Typography as="div" className="text-content-secondary" variant="body-sm">
                              {format.scope(scope).map((part) => (
                                <div key={part.name}>{`${part.name}: ${part.values}`}</div>
                              ))}
                            </Typography>
                          </div>
                          <ul className="m-0 grid min-w-0 list-none content-start gap-1.5 p-0 @min-[44rem]/page:pt-px">
                            {from.map((part) => (
                              <Source
                                icon={part.icon}
                                key={part.sources[0]!.sourceId}
                                name={part.name}
                                // One source gives all of it, so its scope is the one on the left.
                                scope={
                                  from.length > 1
                                    ? format
                                        .scope(part.scope)
                                        .map(({ values }) => values)
                                        .join('; ')
                                    : ''
                                }
                              />
                            ))}
                          </ul>
                        </li>
                      );
                    })}
                  </ul>
                </li>
              ))}
            </ul>
          ) : (
            <EmptyState
              actions={
                <Button variant="secondary" onClick={back.onBack}>
                  {back.label}
                </Button>
              }
              icon={KeySquare}
              title={t('noAccess')}
              variant="pane"
            />
          )}
        </div>
      )}
    </Page>
  );
}

const Source = ({ icon, name, scope }: { icon: IconGlyph; name: string; scope: string }) => (
  <Typography as="li" className="flex min-w-0 items-start gap-2 text-content-secondary" variant="body-sm">
    <span className="flex h-[1lh] shrink-0 items-center">
      <Icon name={icon} size="sm" />
    </span>
    <span className="min-w-0">
      <span className="text-content-primary">{name}</span>
      {scope ? `, ${scope}` : null}
    </span>
  </Typography>
);
