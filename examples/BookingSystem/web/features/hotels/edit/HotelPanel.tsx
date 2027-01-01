import { Button, EmptyState } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { Hotel } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import type { PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useFocusWhenReplaced } from '../../../shared/panel/useFocusWhenReplaced';
import { KeptEntries } from '../../../shared/step/KeptEntries';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { useAddedHotel } from '../add/useAddedHotel';
import { HotelForm } from './HotelForm';
import { useHotelRecovery } from './useHotelRecovery';
import { keptNameOf, useNameDraft } from './useNameDraft';

function HotelGone({ replacesForm, name }: { replacesForm: boolean; name: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const ref = useFocusWhenReplaced(replacesForm);
  const recovery = useHotelRecovery({ name });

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
  const label = useHotelLabel();
  const draft = useNameDraft(hotel?.name ?? '', { hotelId, version: hotel?.version }, added.handed);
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
  // Another hotel starts with its own name, not with what was typed for this one.
  return <HotelOfAddress hotelId={params.id!} key={params.id} />;
}

function HotelOfAddress({ hotelId }: { hotelId: string }) {
  const { t } = useTranslation();
  const { managed, managesAll } = useHotel();
  const listed = managed.find((one) => one.hotelId === hotelId);
  const [openedListed] = useState(listed !== undefined);
  const step = useStep();
  const store = useStepStore();
  const kept = keptNameOf(store.draft(step));
  // With a right for all hotels a hotel that is not managed is gone; otherwise the right to it was lost.
  const lost = !listed && !managesAll;
  // What was sent may hold what the user did not type: it goes with the right.
  useEffect(() => {
    if (lost) {
      store.forget(step);
    }
  }, [lost, store, step]);

  // A hotel that was there when the panel opened keeps its form, with the reason.
  if (kept && (lost || (!listed && !openedListed))) {
    return <UnsavableHotel title={t(lost ? 'noLongerAllowed.title' : 'hotels.gone')} typed={kept.name} />;
  }

  return <OpenHotel hotelId={hotelId} listed={listed} />;
}
