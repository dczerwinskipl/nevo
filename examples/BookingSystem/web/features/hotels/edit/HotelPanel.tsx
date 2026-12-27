import { Button, EmptyState } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { Hotel } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import type { PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { HotelForm } from './HotelForm';

/** The hotel of the address among those the user manages. */
export function HotelPanel({ params }: { params: PanelParams }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const hotel = useHotel().managed.find((one) => one.hotelId === params.id);

  return hotel ? (
    // Another hotel starts with its own name, not with what was typed for this one.
    <HotelForm hotel={hotel} key={hotel.hotelId} />
  ) : (
    <PanelBody>
      <EmptyState
        actions={
          <Button variant="secondary" onClick={() => void navigate({ to: '/hotels', search: true })}>
            {t('hotels.back')}
          </Button>
        }
        icon={Hotel}
        title={t('hotels.gone')}
        variant="pane"
      />
    </PanelBody>
  );
}
