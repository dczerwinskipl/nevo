import { AppNavigationFrame, NavigationList, NavigationRow, type IconGlyph } from '@nevo/ui';
import { defaultNevoBrand, NevoBrandLogo } from '@nevo/ui/brand';
import { Link, useRouterState } from '@tanstack/react-router';
import { CalendarDays, DoorOpen, Hotel } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import type { Choice } from './hotelChoice';
import { HotelSwitch } from './HotelSwitch';
import { PATHS, placeAt } from './paths';
import type { Place } from './places';
import { useNavigationFocus } from './useNavigationFocus';
import { UserMenu } from './UserMenu';

const SHOWN: Record<Place, { icon: IconGlyph; label: string }> = {
  reservations: { icon: CalendarDays, label: 'reservations.title' },
  rooms: { icon: DoorOpen, label: 'rooms.title' },
  hotels: { icon: Hotel, label: 'hotels.title' },
};

interface NavigationProps {
  hotel?: Choice;
  hotels: readonly Choice[];
  places: readonly Place[];
  onChooseHotel: (hotelId: string) => void;
}

export function Navigation({ hotel, hotels, places, onChooseHotel }: NavigationProps) {
  const { t } = useTranslation();
  const current = useRouterState({ select: (router) => placeAt(router.location.pathname) });
  useNavigationFocus();

  return (
    <AppNavigationFrame
      brand={<NevoBrandLogo {...defaultNevoBrand} product="booking" type="horizontal" />}
      footer={<UserMenu />}
      label={t('navigation.label')}
    >
      <HotelSwitch hotel={hotel} hotels={hotels} onChoose={onChooseHotel} />
      <NavigationList>
        {places.map((place) => (
          <NavigationRow
            active={current === place}
            icon={SHOWN[place].icon}
            key={place}
            label={t(SHOWN[place].label)}
            renderLink={(children, className) => (
              <Link className={className} to={PATHS[place]}>
                {children}
              </Link>
            )}
            selectionTreatment="surface"
          />
        ))}
      </NavigationList>
    </AppNavigationFrame>
  );
}
