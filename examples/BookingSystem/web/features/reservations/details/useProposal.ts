import { useTranslation } from 'react-i18next';

import type { BarAction } from '../../../shared/panel/ActionBar';
import { useFreeRooms } from '../../rooms/read-model';
import { useDatePreview } from '../change-dates/useDatePreview';
import type { Reservation } from '../read-model';

export function useProposal(row: Reservation, expired: boolean, inactive: boolean) {
  const { t } = useTranslation();
  const preview = useDatePreview(row);
  const check = useFreeRooms(expired ? row.hotelId : undefined, row.proposal ?? row);
  const taken = expired && !inactive && !!check.data && !check.data.some((room) => room.roomId === row.roomId);
  const choose = expired && !taken;
  const actions: BarAction[] = [
    expired && check.isError
      ? { id: 'retry', label: t('retry'), onPress: () => void check.refetch() }
      : {
          id: 'proposal',
          label: t(choose ? 'dates.chooseNew' : taken ? 'reservation.tryConfirm' : 'dates.confirmNew'),
          onPress: choose ? preview.open : () => void preview.run('confirm'),
          disabled: choose && (inactive || check.isFetching),
          reason: choose && inactive ? t('reservation.outOfUseNoDates') : undefined,
        },
    { id: 'keep', label: t('dates.keepPresent'), variant: 'secondary', onPress: () => void preview.run('keep') },
  ];
  return { ...preview, actions, taken, unchecked: expired && check.isError };
}
