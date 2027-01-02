import { useTranslation } from 'react-i18next';

import { useHotelLabel } from '../../../shared/hotel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { KeptEntries } from '../../../shared/step/KeptEntries';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useHotelRecovery } from './useHotelRecovery';

/**
 * A draft whose hotel may not be read, or is not there: only what was typed stays (N8). An operation that has no result
 * is still named above it, as long as it may be repeated.
 */
export function UnsavableHotel({ hotelId, title, typed }: { hotelId: string; title: string; typed: string }) {
  const { t } = useTranslation();
  const label = useHotelLabel();
  const recovery = useHotelRecovery({ name: label(hotelId, undefined) });

  return (
    <PanelBody>
      <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
        <RecoveryNotice of={recovery} />
        <KeptEntries entries={[[t('hotels.name'), typed]]} hint={t('review.kept')} title={title} />
      </div>
    </PanelBody>
  );
}
