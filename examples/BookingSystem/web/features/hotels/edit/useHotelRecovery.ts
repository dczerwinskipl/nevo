import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { useRecovery } from '../../../shared/step/useRecovery';
import { HOTELS_KEY, type Hotel } from '../read-model';
import { addHotelOperation, deleteHotelOperation, renameHotelOperation } from './operations';
import type { HotelChange } from './useHotelChange';
import type { NameDraft } from './useNameDraft';

/**
 * The unfinished "Save name" or "Delete hotel". `name`: what the hotel is called now. `draft` and `change` are missing
 * where nothing can be done with the hotel.
 */
export function useHotelRecovery({ name, draft, change }: { name: string; draft?: NameDraft; change?: HotelChange }) {
  const { t } = useTranslation();
  const { managesAll } = useHotel();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const read = async ({ hotelId }: { hotelId: string }) => {
    await queries.invalidateQueries({ queryKey: HOTELS_KEY });

    return queries.getQueryData<readonly Hotel[]>(HOTELS_KEY)?.find((one) => one.hotelId === hotelId)?.version;
  };
  const save = (operation: typeof renameHotelOperation | typeof addHotelOperation) => ({
    operation,
    action: t('hotels.save'),
    told: change?.busy !== undefined || change?.failure?.action === 'save',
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
      told: change?.busy !== undefined || change?.failure?.action === 'delete',
      done: () => t(managesAll ? 'hotels.deleted' : 'hotels.nameRemoved', { name }),
      // Deleted meanwhile is what was wanted.
      doneWhen: 'gone',
      read,
      // As after a press: the panel closes before the hotel leaves the list, or the hotel loses its name and stays.
      applied: async ({ hotelId }: { hotelId: string }, left: boolean) => {
        if (managesAll && !left) {
          await navigate({ to: '/hotels', search: true, resetScroll: false });
        }
        queries.setQueryData<readonly Hotel[]>(HOTELS_KEY, (hotels) => hotels?.filter((one) => one.hotelId !== hotelId));
        await queries.invalidateQueries({ queryKey: HOTELS_KEY });
      },
      settled: () => draft?.clear(),
      failed: (answer) => change?.report('delete', answer),
    },
  ]);
}
