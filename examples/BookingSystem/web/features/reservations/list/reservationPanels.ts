import { withoutSlash, type PanelTarget } from '../../../shared/panel/panel';
import { reservationPanel } from '../details/reservationPanel';
import { NEW_RESERVATION_SEARCH, newReservationPanel } from '../reserve/newReservationPanel';

const LIST = '/reservations';

/** The panel and step that an address under the list of reservations asks for. */
export function reservationPanelAt(pathname: string): PanelTarget | null {
  const [, id, second] = /^\/reservations\/([^/]+)(?:\/([^/]+))?$/.exec(withoutSlash(pathname)) ?? [];
  if (!id) {
    return null;
  }
  const address = `${LIST}/${id}`;
  if (id === 'new') {
    const params = {
      key: 'new-reservation',
      list: LIST,
      addresses: { choose: address, summary: `${address}/summary` },
      ownSearch: NEW_RESERVATION_SEARCH,
    };

    return second === 'summary'
      ? { definition: newReservationPanel, params, step: 'summary', parent: { address, name: 'reservations.new' } }
      : { definition: newReservationPanel, params, step: 'choose' };
  }
  const params = {
    key: `reservation:${id}`,
    list: LIST,
    addresses: { details: address, dates: `${address}/dates` },
    id,
  };

  return second === 'dates'
    ? { definition: reservationPanel, params, step: 'dates', parent: { address, name: 'reservations.one' } }
    : { definition: reservationPanel, params, step: 'details' };
}
