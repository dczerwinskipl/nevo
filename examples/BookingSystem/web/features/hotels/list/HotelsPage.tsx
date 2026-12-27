import { EmptyState, InformationList } from '@nevo/ui';
import { useNavigate, useRouterState } from '@tanstack/react-router';
import { Hotel } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel } from '../../../shared/hotel';
import { ListWithPanel } from '../../../shared/panel/ListWithPanel';
import { PanelRow } from '../../../shared/panel/PanelRow';
import { hotelPanelAt } from './hotelPanels';

export function HotelsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const pathname = useRouterState({ select: (router) => router.location.pathname });
  const { managed } = useHotel();
  const label = useHotelLabel();
  const panel = hotelPanelAt(pathname);
  const open = (id: string) =>
    void navigate({ to: '/hotels/$hotelId', params: { hotelId: id }, search: true, resetScroll: false });

  return (
    <ListWithPanel allHotels panel={panel} title={t('hotels.title')}>
      {managed.length ? (
        <InformationList>
          {managed.map((hotel) => (
            <PanelRow
              id={hotel.hotelId}
              key={hotel.hotelId}
              name={label(hotel.hotelId, hotel.name)}
              onOpen={() => open(hotel.hotelId)}
              selected={panel?.params.id === hotel.hotelId}
            />
          ))}
        </InformationList>
      ) : (
        <EmptyState description={t('hotels.addFirst')} icon={Hotel} title={t('hotels.none')} variant="pane" />
      )}
    </ListWithPanel>
  );
}
