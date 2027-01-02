import { withoutSlash, type PanelTarget } from '../../../shared/panel/panel';
import { newHotelPanel } from '../add/panel';
import { hotelPanel } from '../details/panel';

const LIST = '/hotels';

/** The panel that an address under the list of hotels asks for. */
export function hotelPanelAt(pathname: string): PanelTarget | null {
  const [, id] = /^\/hotels\/([^/]+)$/.exec(withoutSlash(pathname)) ?? [];
  if (!id) {
    return null;
  }
  const params = { key: `hotel:${id}`, list: LIST, addresses: { hotel: `${LIST}/${id}` }, id };

  return { definition: id === 'new' ? newHotelPanel : hotelPanel, params, step: 'hotel' };
}
