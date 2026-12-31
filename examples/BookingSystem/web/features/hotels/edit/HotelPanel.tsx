import { Button, EmptyState } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { Hotel } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, type ManagedHotel } from '../../../shared/hotel';
import type { PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useFocusWhenReplaced } from '../../../shared/panel/useFocusWhenReplaced';
import { useAddedHotel } from '../add/useAddedHotel';
import { HotelForm } from './HotelForm';
import { useNameDraft } from './useNameDraft';

function HotelGone({ replacesForm }: { replacesForm: boolean }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const ref = useFocusWhenReplaced(replacesForm);

  return (
    <PanelBody>
      <div className="contents" ref={ref}>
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
      </div>
    </PanelBody>
  );
}

/**
 * A hotel of the panel with what is typed for it. The form stays for a hotel that left the list when something was
 * typed, so that it can still be read.
 */
function OpenHotel({ hotelId, listed }: { hotelId: string; listed?: ManagedHotel }) {
  const [last, setLast] = useState(listed);
  if (listed && (listed.name !== last?.name || listed.readsRooms !== last?.readsRooms)) {
    setLast(listed);
  }
  const hotel = listed ?? last;
  const added = useAddedHotel(hotelId);
  const draft = useNameDraft(hotel?.name ?? '', added.handed);
  const [openedWithForm] = useState(listed !== undefined);

  return hotel && (listed || draft.typed) ? (
    <HotelForm added={added} draft={draft} hotel={hotel} listed={listed !== undefined} />
  ) : (
    <HotelGone replacesForm={openedWithForm} />
  );
}

/** The hotel of the address among those the user manages. */
export function HotelPanel({ params }: { params: PanelParams }) {
  const hotel = useHotel().managed.find((one) => one.hotelId === params.id);

  // Another hotel starts with its own name, not with what was typed for this one.
  return <OpenHotel hotelId={params.id!} key={params.id} listed={hotel} />;
}
