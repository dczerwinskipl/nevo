import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { useRecovery } from '../../../shared/step/useRecovery';
import { addHotelOperation, deleteHotelOperation, renameHotelOperation } from './operations';
import type { HotelChange } from './useHotelChange';
import type { NameDraft } from './useNameDraft';

/**
 * The unfinished "Save name" or "Delete hotel". `name`: what the hotel is called now. `offered`: which buttons the
 * panel has. `draft` and `change` are missing where the hotel is gone.
 */
export function useHotelRecovery({
  name,
  draft,
  change,
  offered = { save: false, delete: false },
}: {
  name: string;
  draft?: NameDraft;
  change?: HotelChange;
  offered?: { save: boolean; delete: boolean };
}) {
  const { t } = useTranslation();
  const { managesAll } = useHotel();
  const read = async ({ hotelId }: { hotelId: string }) => {
    await change?.readAgain();

    return change?.hotelVersion(hotelId);
  };
  const save = (operation: typeof renameHotelOperation | typeof addHotelOperation) => ({
    operation,
    action: t('hotels.save'),
    offered: offered.save,
    done: (sent: { name: string }) => t('hotels.saved', { name: sent.name }),
    read,
    settled: (sent: { name: string }) => draft?.clearSent(sent.name),
    failed: (answer: Parameters<HotelChange['report']>[1]) => change?.report('save', answer),
  });

  return useRecovery([
    save(renameHotelOperation),
    save(addHotelOperation),
    {
      operation: deleteHotelOperation,
      action: t('hotels.delete'),
      offered: offered.delete,
      done: () => t(managesAll ? 'hotels.deleted' : 'hotels.nameRemoved', { name }),
      failed: (answer) => change?.report('delete', answer),
    },
  ]);
}
