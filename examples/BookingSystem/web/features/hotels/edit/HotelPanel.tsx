import { Button, EmptyState } from '@nevo/ui';
import { useNavigate, useRouterState } from '@tanstack/react-router';
import { Hotel } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, type ManagedHotel } from '../../../shared/hotel';
import type { PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { HotelForm } from './HotelForm';
import { useNameDraft } from './useNameDraft';

function HotelGone() {
  const { t } = useTranslation();
  const navigate = useNavigate();

  return (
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

/**
 * A hotel of the panel with what is typed for it. The form stays for a hotel that left the list when something was
 * typed, so that it can still be read.
 */
function OpenHotel({ listed }: { listed?: ManagedHotel }) {
  const [last, setLast] = useState(listed);
  if (listed && (listed.name !== last?.name || listed.readsRooms !== last?.readsRooms)) {
    setLast(listed);
  }
  const hotel = listed ?? last;
  // What "Add hotel" typed for a hotel that was added already.
  const handed = useRouterState({ select: ({ location }) => location.state.draftName });
  const draft = useNameDraft(hotel?.name ?? '', handed);

  return hotel && (listed || draft.typed) ? (
    <HotelForm draft={draft} hotel={hotel} listed={listed !== undefined} />
  ) : (
    <HotelGone />
  );
}

/** The hotel of the address among those the user manages. */
export function HotelPanel({ params }: { params: PanelParams }) {
  const hotel = useHotel().managed.find((one) => one.hotelId === params.id);

  // Another hotel starts with its own name, not with what was typed for this one.
  return <OpenHotel key={params.id} listed={hotel} />;
}
