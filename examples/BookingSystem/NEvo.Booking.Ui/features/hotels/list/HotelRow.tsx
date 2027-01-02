import { useTranslation } from 'react-i18next';

import { useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import { PanelRow } from '../../../shared/panel/PanelRow';
import { useRoomCount } from '../useRoomCount';

/** A hotel: its name and how many rooms it has. */
export function HotelRow({
  hotel,
  namesKnown,
  selected,
  onOpen,
}: {
  hotel: ManagedHotel;
  /** Without the names nobody can say that a hotel has none. */
  namesKnown: boolean;
  selected: boolean;
  onOpen: () => void;
}) {
  const { t, i18n } = useTranslation();
  const label = useHotelLabel();
  const count = useRoomCount(hotel);
  const rooms =
    count === undefined
      ? undefined
      : count === null
        ? t('hotels.unknownCount')
        : count
          ? t('hotels.roomCount', { count })
          : t('hotels.noRooms');
  const unnamed = namesKnown && !hotel.name;

  return (
    <PanelRow
      details={
        unnamed
          ? [t('hotels.unnamed'), rooms?.toLocaleLowerCase(i18n.language)].filter(Boolean).join(', ')
          : // Keeps the height of the row while the number is read.
            (rooms ?? '\u00a0')
      }
      id={hotel.hotelId}
      name={label(hotel.hotelId, hotel.name)}
      onOpen={onOpen}
      selected={selected}
    />
  );
}
