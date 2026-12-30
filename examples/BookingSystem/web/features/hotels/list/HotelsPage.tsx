import { Alert, Button, EmptyState, InformationList } from '@nevo/ui';
import { useNavigate, useRouterState } from '@tanstack/react-router';
import { Hotel, Plus } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ListWithPanel } from '../../../shared/panel/ListWithPanel';
import { useHotels } from '../read-model';
import { hotelPanelAt } from './hotelPanels';
import { HotelRow } from './HotelRow';
import { hotelRows } from './hotelRows';

export function HotelsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const pathname = useRouterState({ select: (router) => router.location.pathname });
  const { managed, managesAll } = useHotel();
  const names = useHotels(true);
  const panel = hotelPanelAt(pathname);
  const open = (id: string) =>
    void navigate({ to: '/hotels/$hotelId', params: { hotelId: id }, search: true, resetScroll: false });

  return (
    <ListWithPanel
      actions={
        managesAll ? [{ id: 'add', label: t('hotels.add'), icon: Plus, primary: true, onPress: () => open('new') }] : []
      }
      allHotels
      panel={panel}
      title={t('hotels.title')}
    >
      {names.isError ? (
        <Alert
          actions={
            <Button size="sm" variant="secondary" onClick={() => void names.refetch()}>
              {t('retry')}
            </Button>
          }
          role="alert"
          title={t('hotelsUnreadable')}
          tone="danger"
        />
      ) : null}
      {managed.length ? (
        <InformationList>
          {hotelRows(managed).map((hotel) => (
            <HotelRow
              hotel={hotel}
              key={hotel.hotelId}
              namesKnown={names.data !== undefined && !names.isError}
              onOpen={() => open(hotel.hotelId)}
              selected={panel?.params.id === hotel.hotelId}
            />
          ))}
        </InformationList>
      ) : (
        <EmptyState
          description={managesAll ? t('hotels.addFirst') : undefined}
          icon={Hotel}
          title={t('hotels.none')}
          variant="pane"
        />
      )}
    </ListWithPanel>
  );
}
