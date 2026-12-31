import { Button, EmptyState } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { Hotel } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, type ManagedHotel } from '../../../shared/hotel';
import { madeUpHotelDraft, madeUpOtherAction, madeUpRightLost } from '../../../shared/made-up';
import type { PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useFocusWhenReplaced } from '../../../shared/panel/useFocusWhenReplaced';
import { KeptEntries } from '../../../shared/step/KeptEntries';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useRecovery } from '../../../shared/step/useRecovery';
import { useAddedHotel } from '../add/useAddedHotel';
import { HotelForm } from './HotelForm';
import { useNameDraft } from './useNameDraft';

function HotelGone({ replacesForm }: { replacesForm: boolean }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const ref = useFocusWhenReplaced(replacesForm);
  const recovery = useRecovery({ done: t('hotels.deleted', { name: '' }) });

  return (
    <PanelBody>
      <div className="grid gap-4" ref={ref}>
        <RecoveryNotice action={t(madeUpOtherAction() ? 'hotels.delete' : 'hotels.save')} of={recovery} />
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
  const [restored] = useState(() => (madeUpOtherAction() ? undefined : madeUpHotelDraft()));
  const draft = useNameDraft(hotel?.name ?? '', added.handed ?? restored);
  const [openedWithForm] = useState(listed !== undefined);

  return hotel && (listed || draft.typed) ? (
    <HotelForm added={added} draft={draft} hotel={hotel} listed={listed !== undefined} />
  ) : (
    <HotelGone replacesForm={openedWithForm} />
  );
}

/** MADE-UP: a restored draft whose hotel may not be read, or is not there: only what was typed stays. */
function UnsavableHotel({ title }: { title: string }) {
  const { t } = useTranslation();

  return (
    <PanelBody>
      <KeptEntries entries={[[t('hotels.name'), madeUpHotelDraft()!]]} hint={t('review.kept')} title={title} />
    </PanelBody>
  );
}

/** The hotel of the address among those the user manages. */
export function HotelPanel({ params }: { params: PanelParams }) {
  const { t } = useTranslation();
  const hotel = useHotel().managed.find((one) => one.hotelId === params.id);

  if (madeUpHotelDraft() && !madeUpOtherAction() && (madeUpRightLost() || !hotel)) {
    return <UnsavableHotel title={t(madeUpRightLost() ? 'noLongerAllowed.title' : 'hotels.gone')} />;
  }

  // Another hotel starts with its own name, not with what was typed for this one.
  return <OpenHotel hotelId={params.id!} key={params.id} listed={hotel} />;
}
