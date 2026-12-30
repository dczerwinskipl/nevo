import { getLocalTimeZone, today as todayIn } from '@internationalized/date';
import {
  Button,
  Drawer,
  DrawerBody,
  DrawerContent,
  DrawerFooter,
  DrawerHeader,
  DrawerTitle,
  IconButton,
  Popover,
  PopoverContent,
  PopoverTrigger,
  Typography,
} from '@nevo/ui';
import { CalendarDays, ListFilter, X } from 'lucide-react';
import { useState, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';

import { usePhoneWindow } from '../../../shared/page/usePhoneWindow';
import { useDayText } from '../dayText';
import { DaysFilter } from './DaysFilter';
import type { ListAddress } from './listAddress';
import { RoomFilter, type RoomOption } from './RoomFilter';

export interface ListFiltersProps {
  /** Off for a user who may not read the rooms of the hotel. */
  roomOffered: boolean;
  rooms: readonly RoomOption[];
  roomsUnreadable: boolean;
  roomId?: string;
  days: ListAddress['days'];
  /** Of the view with its filters; missing while it is not known. */
  total?: number;
  onChange: (changes: Partial<ListAddress>) => void;
  onClear: () => void;
  /** Set on a button that is there with and without filters. */
  afterClear: RefObject<HTMLButtonElement | null>;
}

const Count = ({ children }: { children: string }) => (
  <Typography as="p" className="m-0 text-content-secondary tabular-nums" variant="body-sm">
    {children}
  </Typography>
);

/** The filters above the list, in a wide window. */
function FilterBar(props: ListFiltersProps) {
  const { roomOffered, rooms, roomsUnreadable, roomId, days, total, onChange, onClear, afterClear } = props;
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const dayText = useDayText(todayIn(getLocalTimeZone()));

  return (
    <div className="flex flex-wrap items-center gap-2">
      {roomOffered ? (
        <div className="w-48">
          <RoomFilter
            disabled={roomsUnreadable}
            onChange={(next) => onChange({ roomId: next })}
            rooms={rooms}
            value={roomId}
          />
        </div>
      ) : null}
      <Popover onOpenChange={setOpen} open={open}>
        <PopoverTrigger asChild>
          <Button leadingIcon={CalendarDays} ref={afterClear} variant="secondary">
            {days ? dayText.range(days.first, days.last) : t('reservations.days')}
          </Button>
        </PopoverTrigger>
        <PopoverContent align="start" aria-label={t('reservations.days')} className="w-80 p-3">
          <DaysFilter
            onChange={(next) => {
              onChange({ days: next });
              setOpen(false);
            }}
            value={days}
          />
        </PopoverContent>
      </Popover>
      {roomId || days ? <IconButton aria-label={t('reservations.clearFilters')} icon={X} onClick={onClear} /> : null}
      {total ? (
        <div className="ml-auto">
          <Count>{t('reservations.count', { count: total })}</Count>
        </div>
      ) : null}
    </div>
  );
}

/** On a phone: a line that says what is filtered, and a sheet with the filters. */
function FilterSheet(props: ListFiltersProps) {
  const { roomOffered, rooms, roomsUnreadable, roomId, days, total, onChange, onClear, afterClear } = props;
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const dayText = useDayText(todayIn(getLocalTimeZone()));
  const room = rooms.find((one) => one.roomId === roomId);
  const filtered = [room?.name, days && dayText.range(days.first, days.last)].filter(Boolean).join(', ');

  return (
    <div className="flex items-center gap-2">
      <div className="flex min-w-0 flex-1 items-center gap-2">
        <div className="min-w-0 break-words">
          <Count>{filtered || (total ? t('reservations.count', { count: total }) : '')}</Count>
        </div>
        {roomId || days ? (
          <Button onClick={onClear} size="sm" variant="ghost">
            {t('reservations.clear')}
          </Button>
        ) : null}
      </div>
      <Button leadingIcon={ListFilter} onClick={() => setOpen(true)} ref={afterClear} variant="secondary">
        {t('reservations.filters')}
      </Button>
      <Drawer onOpenChange={setOpen} open={open}>
        <DrawerContent
          aria-describedby={undefined}
          closeLabel={t('dismiss')}
          // The button that opened the sheet is no trigger of it, so nothing else gives the focus back.
          onCloseAutoFocus={(event) => {
            event.preventDefault();
            afterClear.current?.focus();
          }}
          side="bottom"
        >
          <DrawerHeader>
            <DrawerTitle>{t('reservations.filters')}</DrawerTitle>
          </DrawerHeader>
          <DrawerBody>
            <div className="grid gap-4">
              {roomOffered ? (
                <RoomFilter
                  disabled={roomsUnreadable}
                  onChange={(next) => onChange({ roomId: next })}
                  rooms={rooms}
                  value={roomId}
                />
              ) : null}
              <DaysFilter onChange={(next) => onChange({ days: next })} value={days} />
            </div>
          </DrawerBody>
          <DrawerFooter>
            <Button onClick={() => setOpen(false)} width="full">
              {total === undefined ? t('reservations.show') : t('reservations.showCount', { count: total })}
            </Button>
          </DrawerFooter>
        </DrawerContent>
      </Drawer>
    </div>
  );
}

export function ListFilters(props: ListFiltersProps) {
  const phone = usePhoneWindow();

  return phone ? <FilterSheet {...props} /> : <FilterBar {...props} />;
}
