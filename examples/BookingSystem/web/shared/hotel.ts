import { createContext, useContext } from 'react';
import { useTranslation } from 'react-i18next';

import type { Permission } from './rights';

export interface HotelName {
  hotelId: string;
  /** Missing when nobody gave the hotel a name, or the names cannot be read. */
  name?: string;
}

/** The hotel the user works in, as every page sees it. The application provides it. */
export interface CurrentHotel {
  /** Missing when there is no hotel to choose. */
  hotelId?: string;
  name?: string;
  /** More than one hotel can be chosen. */
  several: boolean;
  /** The hotels that can be chosen. */
  hotels: readonly HotelName[];
  /** The hotels the user may name and delete, whichever is chosen. */
  managed: readonly HotelName[];
  /** Changes the hotel for the content of an open panel, which stays open. Use `useContentHotel`. */
  showHotel: (hotelId: string) => void;
  /** `undefined`: the rights of that module could not be read. */
  may: (permission: Permission) => boolean | undefined;
  /** Set when a part of the rights is unknown and the user may be missing places; reads them again. */
  retryRights?: () => void;
}

export const HotelContext = createContext<CurrentHotel | undefined>(undefined);

export function useHotel(): CurrentHotel {
  const hotel = useContext(HotelContext);
  if (!hotel) {
    throw new Error('There is no hotel around this component.');
  }

  return hotel;
}

/** The name of a hotel, or the end of its id when nobody gave it one or the names cannot be read. */
export function useHotelLabel() {
  const { t } = useTranslation();

  return (hotelId: string, name: string | undefined) => name ?? t('hotel.unnamed', { end: hotelId.slice(-6) });
}
