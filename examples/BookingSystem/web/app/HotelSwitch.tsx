import { Icon, Menu, MenuContent, MenuRadioGroup, MenuRadioItem, MenuTrigger, Typography } from '@nevo/ui';
import { BedDouble, ChevronsUpDown } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useHotelLabel } from '../shared/hotel';
import type { Choice } from './hotelChoice';

interface HotelSwitchProps {
  hotel?: Choice;
  hotels: readonly Choice[];
  onChoose: (hotelId: string) => void;
}

/** The top of the navigation: the hotel the user works in; with several of them it is the menu to choose one. */
export function HotelSwitch({ hotel, hotels, onChoose }: HotelSwitchProps) {
  const { t } = useTranslation();
  const label = useHotelLabel();
  const name = hotel && label(hotel.hotelId, hotel.name);
  const several = hotel !== undefined && hotels.length > 1;
  const shown = (
    <>
      <span className="flex size-8 shrink-0 items-center justify-center rounded-control bg-action-primary text-content-on-primary">
        <Icon name={BedDouble} size="md" />
      </span>
      <span className="grid min-w-0 flex-1 text-left">
        {/* The whole name: it is what is cut everywhere else. */}
        <Typography as="span" className="break-words" variant="title-sm">
          {name ?? t('product')}
        </Typography>
        {name ? (
          <Typography as="span" className="text-content-secondary" variant="body-sm">
            {t('product')}
          </Typography>
        ) : null}
      </span>
    </>
  );

  if (!several) {
    return <div className="flex min-w-0 items-center gap-3">{shown}</div>;
  }

  return (
    <Menu>
      <MenuTrigger asChild>
        {/* No component of Nevo UI is a two-line menu button at the place of a brand. */}
        <button
          aria-label={t('hotelSwitch', { hotel: name })}
          className="flex min-h-11 w-full min-w-0 items-center gap-3 rounded-control outline-none hover:bg-surface-hover focus-visible:ring-2 focus-visible:ring-focus-ring"
          type="button"
        >
          {shown}
          <Icon name={ChevronsUpDown} size="sm" />
        </button>
      </MenuTrigger>
      <MenuContent align="start">
        <MenuRadioGroup value={hotel.hotelId} onValueChange={onChoose}>
          {hotels.map(({ hotelId, name: own }) => (
            <MenuRadioItem key={hotelId} value={hotelId}>
              {/* Wraps: two long names that are cut look the same. */}
              <span className="block break-words whitespace-normal">{label(hotelId, own)}</span>
            </MenuRadioItem>
          ))}
        </MenuRadioGroup>
      </MenuContent>
    </Menu>
  );
}
