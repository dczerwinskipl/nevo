import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue, Typography } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { useHotelLabel } from '../shared/hotel';
import type { Choice } from './hotelChoice';

interface HotelSwitchProps {
  hotel?: Choice;
  hotels: readonly Choice[];
  onChoose: (hotelId: string) => void;
}

/**
 * The hotel the user works in, under the name of the application. With several hotels it is a picker: a long name is cut
 * there and whole in the list. With one it is text, which wraps, because nothing else would show the rest.
 */
export function HotelSwitch({ hotel, hotels, onChoose }: HotelSwitchProps) {
  const { t } = useTranslation();
  const label = useHotelLabel();

  if (!hotel) {
    return null;
  }
  const name = label(hotel.hotelId, hotel.name);

  if (hotels.length < 2) {
    return (
      <Typography as="p" className="break-words px-2 pb-3" variant="title-sm">
        {name}
      </Typography>
    );
  }

  return (
    <div className="pb-3">
      <Select value={hotel.hotelId} onValueChange={onChoose}>
        <SelectTrigger aria-label={t('hotelSwitch', { hotel: name })}>
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          {hotels.map(({ hotelId, name: own }) => (
            <SelectItem key={hotelId} value={hotelId}>
              {label(hotelId, own)}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    </div>
  );
}
