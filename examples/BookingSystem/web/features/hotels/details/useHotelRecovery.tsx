import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel } from '../../../shared/hotel';
import { Translated } from '../../../shared/panel/failures';
import { useRecovery } from '../../../shared/step/useRecovery';
import type { HotelStep } from '../hotelStep';
import { addHotelOperation, deleteHotelOperation, renameHotelOperation } from '../operations';
import { HOTELS_KEY, useAfterHotelChange, type Hotel } from '../read-model';
import type { NameDraft } from '../useNameDraft';

/**
 * The unfinished "Save name" or "Delete hotel". `name`: what the hotel is called now. `draft` and `stepState` are
 * missing where nothing can be done with the hotel.
 */
export function useHotelRecovery({
  name,
  draft,
  stepState,
}: {
  name: string;
  draft?: NameDraft;
  stepState?: HotelStep;
}) {
  const { t } = useTranslation();
  const { managesAll } = useHotel();
  const label = useHotelLabel();
  const lost = (title: 'hotels.saveFailed' | 'hotels.deleteFailed', { hotelId }: { hotelId: string }) => ({
    title: <Translated id={title} />,
    // A hotel without a name is called as everywhere else.
    subject: label(hotelId, name || undefined),
  });
  const navigate = useNavigate();
  const queries = useQueryClient();
  const { readAgain, hotelVersion } = useAfterHotelChange();
  const read = async ({ hotelId }: { hotelId: string }) => {
    await queries.invalidateQueries({ queryKey: HOTELS_KEY });

    return hotelVersion(hotelId);
  };
  const save = (operation: typeof renameHotelOperation | typeof addHotelOperation) => ({
    operation,
    action: t('hotels.save'),
    told: stepState?.busy !== undefined || stepState?.failure?.action === 'save',
    done: (sent: { name: string }) => t('hotels.saved', { name: sent.name }),
    read,
    settled: (sent: { name: string }, outcome: 'done' | 'changed', answer: Parameters<NameDraft['clearSent']>[2]) =>
      draft?.clearSent(sent.name, outcome, answer),
    failed:
      stepState &&
      ((answer: Parameters<HotelStep['report']>[1]) => {
        stepState.report('save', answer);
        void readAgain();
      }),
    lost: (sent: { hotelId: string }) => lost('hotels.saveFailed', sent),
  });

  return useRecovery([
    save(renameHotelOperation),
    save(addHotelOperation),
    {
      operation: deleteHotelOperation,
      action: t('hotels.delete'),
      told: stepState?.busy !== undefined || stepState?.failure?.action === 'delete',
      done: () => t(managesAll ? 'hotels.deleted' : 'hotels.nameRemoved', { name }),
      // Deleted meanwhile is what was wanted.
      doneWhen: 'gone',
      read,
      // As after a press: the panel closes before the hotel leaves the list, or the hotel loses its name and stays.
      applied: async ({ hotelId }: { hotelId: string }, left: boolean) => {
        if (managesAll && !left) {
          await navigate({ to: '/hotels', search: true, resetScroll: false });
        }
        queries.setQueryData<readonly Hotel[]>(HOTELS_KEY, (hotels) =>
          hotels?.filter((one) => one.hotelId !== hotelId),
        );
        await queries.invalidateQueries({ queryKey: HOTELS_KEY });
      },
      settled: () => draft?.clear(),
      failed:
        stepState &&
        ((answer) => {
          stepState.report('delete', answer);
          void readAgain();
        }),
      lost: (sent: { hotelId: string }) => lost('hotels.deleteFailed', sent),
    },
  ]);
}
