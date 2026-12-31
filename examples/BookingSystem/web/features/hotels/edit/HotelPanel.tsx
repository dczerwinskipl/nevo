import { Button, EmptyState } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { Hotel } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import type { PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useFocusWhenReplaced } from '../../../shared/panel/useFocusWhenReplaced';
import { KeptEntries } from '../../../shared/step/KeptEntries';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useRestoredDraft } from '../../../shared/step/restored';
import { useRecovery } from '../../../shared/step/useRecovery';
import { useAddedHotel } from '../add/useAddedHotel';
import { HotelForm } from './HotelForm';
import { useNameDraft } from './useNameDraft';

function HotelGone({ replacesForm, name }: { replacesForm: boolean; name: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const ref = useFocusWhenReplaced(replacesForm);
  const { managesAll } = useHotel();
  const recovery = useRecovery({
    form: 'hotel',
    first: {
      action: t('hotels.save'),
      done: (sent) => t('hotels.saved', { name: sent ?? name }),
    },
    second: {
      action: t('hotels.delete'),
      done: () => t(managesAll ? 'hotels.deleted' : 'hotels.nameRemoved', { name }),
    },
  });

  return (
    <PanelBody>
      <div className="grid gap-4" ref={ref}>
        <RecoveryNotice of={recovery} />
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
  const restored = useRestoredDraft('hotel').draft;
  const label = useHotelLabel();
  const draft = useNameDraft(hotel?.name ?? '', added.handed ?? restored);
  const [openedWithForm] = useState(listed !== undefined);

  return hotel && (listed || draft.typed) ? (
    <HotelForm added={added} draft={draft} hotel={hotel} listed={listed !== undefined} />
  ) : (
    <HotelGone name={label(hotelId, hotel?.name)} replacesForm={openedWithForm} />
  );
}

/** A restored draft whose hotel may not be read, or is not there: only what was typed stays. */
function UnsavableHotel({ title, typed }: { title: string; typed: string }) {
  const { t } = useTranslation();

  return (
    <PanelBody>
      <KeptEntries entries={[[t('hotels.name'), typed]]} hint={t('review.kept')} title={title} />
    </PanelBody>
  );
}

/** The hotel of the address among those the user manages. */
export function HotelPanel({ params }: { params: PanelParams }) {
  const { t } = useTranslation();
  const hotel = useHotel().managed.find((one) => one.hotelId === params.id);
  const restored = useRestoredDraft('hotel');

  if (restored.draft && (restored.rightLost || !hotel)) {
    const title = t(restored.rightLost ? 'noLongerAllowed.title' : 'hotels.gone');

    return <UnsavableHotel title={title} typed={restored.draft} />;
  }

  // Another hotel starts with its own name, not with what was typed for this one.
  return <OpenHotel hotelId={params.id!} key={params.id} listed={hotel} />;
}
