import { useTranslation } from 'react-i18next';

import { PanelBody } from '../../../shared/panel/PanelBody';
import { KeptEntries } from '../../../shared/step/KeptEntries';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import type { KeptRoom } from './useRoomDraft';
import { useRoomRecovery } from './useRoomRecovery';

/**
 * A draft whose room may not be read, or is not there: only what the user entered stays (N8). An operation that has no
 * result is still named above it, as long as it may be repeated.
 */
export function UnsavableRoom({ title, typed }: { title: string; typed: KeptRoom }) {
  const { t } = useTranslation();
  const recovery = useRoomRecovery({ name: typed.name ?? t('rooms.one') });
  const entries: (readonly [string, string | number])[] = [];
  if (typed.name !== undefined) {
    entries.push([t('rooms.name'), typed.name]);
  }
  if (typed.capacity !== undefined) {
    entries.push([t('rooms.capacity'), typed.capacity]);
  }

  return (
    <PanelBody>
      <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
        <RecoveryNotice of={recovery} />
        <KeptEntries entries={entries} hint={t('review.kept')} title={title} />
      </div>
    </PanelBody>
  );
}
