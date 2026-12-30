import { Alert, Button, EmptyState, Icon, InformationList, Skeleton, TextInput, Typography } from '@nevo/ui';
import { useNavigate, useRouterState } from '@tanstack/react-router';
import { DoorOpen, Plus, User } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { isForbidden } from '../../../shared/api/refusal';
import { useHotel } from '../../../shared/hotel';
import { ViewTabs } from '../../../shared/page/ViewTabs';
import { ListWithPanel } from '../../../shared/panel/ListWithPanel';
import { PanelRow } from '../../../shared/panel/PanelRow';
import { useRooms } from '../read-model';
import { roomPanelAt } from './roomPanels';
import { roomRows, type RoomsView } from './roomRows';

export function RoomsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const pathname = useRouterState({ select: (router) => router.location.pathname });
  const { hotelId } = useHotel();
  const rooms = useRooms(hotelId);
  const panel = roomPanelAt(pathname);
  const open = (id: string) =>
    void navigate({ to: '/rooms/$roomId', params: { roomId: id }, search: true, resetScroll: false });

  const search = useRouterState({ select: (router) => router.location.search }) as { view?: string; q?: string };
  const view: RoomsView = search.view === 'inactive' ? 'inactive' : 'active';
  const inactive = view === 'inactive';
  const query = String(search.q ?? '');
  const filter = query.trim();
  const data = isForbidden(rooms.error) ? undefined : rooms.data;
  const rows = data ? roomRows(data, view, query) : [];
  const update = (nextView: string, q: string) =>
    void navigate({
      search: { ...search, view: nextView === 'inactive' ? nextView : undefined, q: q || undefined } as never,
      replace: true,
    });

  return (
    <ListWithPanel
      actions={[{ id: 'add', label: t('rooms.add'), icon: Plus, primary: true, onPress: () => open('new') }]}
      panel={panel}
      title={t('rooms.title')}
    >
      <ViewTabs
        floating={!panel}
        label={t('rooms.which')}
        views={['active', 'inactive'].map((id) => {
          const name = t(id === 'active' ? 'rooms.active' : 'rooms.inactive');
          return { id, name, label: name };
        })}
        value={view}
        onChange={(nextView) => update(nextView, query)}
      >
        {data ? (
          <div className="@container grid grid-cols-1 gap-3">
            <div className="flex items-center justify-between gap-3">
              <div className="min-w-0 w-72">
                <TextInput
                  type="search"
                  aria-label={t('rooms.search')}
                  placeholder={t('rooms.name')}
                  value={query}
                  onChange={(event) => update(view, event.target.value)}
                />
              </div>
              <Typography as="span" variant="body-sm" className="shrink-0 text-content-secondary">
                {t('hotels.roomCount', { count: rows.length })}
              </Typography>
            </div>
            {rows.length ? (
              <InformationList className="-mx-2 grid grid-cols-1 gap-x-4 @2xl:grid-cols-2 @5xl:grid-cols-3">
                {rows.map((room) => {
                  const people = (
                    <Typography
                      as="span"
                      className="inline-flex items-center gap-1 text-content-secondary tabular-nums"
                      variant="body-sm"
                    >
                      <Icon decorative name={User} />
                      <span aria-hidden>{room.capacity}</span>
                      <span className="sr-only">{t('reservations.forPeople', { count: room.capacity })}</span>
                    </Typography>
                  );
                  return inactive ? (
                    <InformationList.Item key={room.roomId}>
                      <InformationList.Content>
                        <Typography as="span" className="break-words" variant="title-sm">
                          {room.name}
                        </Typography>
                      </InformationList.Content>
                      <InformationList.Trailing>{people}</InformationList.Trailing>
                    </InformationList.Item>
                  ) : (
                    <PanelRow
                      trailing={people}
                      id={room.roomId}
                      key={room.roomId}
                      name={room.name}
                      onOpen={() => open(room.roomId)}
                      selected={panel?.params.id === room.roomId}
                    />
                  );
                })}
              </InformationList>
            ) : (
              <EmptyState
                variant="pane"
                icon={DoorOpen}
                title={t(filter ? 'rooms.noMatch' : inactive ? 'rooms.noInactive' : 'rooms.noRooms')}
                description={filter ? t('rooms.noFit', { text: query }) : inactive ? undefined : t('rooms.first')}
              />
            )}
          </div>
        ) : rooms.isError ? (
          <Alert
            actions={
              <Button size="sm" variant="secondary" onClick={() => void rooms.refetch()}>
                {t('retry')}
              </Button>
            }
            role="alert"
            title={t(isForbidden(rooms.error) ? 'noLongerAllowed.title' : 'rooms.failed')}
            tone="danger"
          >
            {isForbidden(rooms.error) ? t('noLongerAllowed.hint') : undefined}
          </Alert>
        ) : (
          <Skeleton className="h-24" />
        )}
      </ViewTabs>
    </ListWithPanel>
  );
}
