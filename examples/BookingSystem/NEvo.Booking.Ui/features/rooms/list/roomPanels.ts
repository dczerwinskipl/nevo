import { withoutSlash, type PanelTarget } from '../../../shared/panel/panel';
import { newRoomPanel } from '../add/panel';
import { roomPanel } from '../details/panel';

const LIST = '/rooms';

/** The panel that an address under the list of rooms asks for. */
export function roomPanelAt(pathname: string): PanelTarget | null {
  const [, id] = /^\/rooms\/([^/]+)$/.exec(withoutSlash(pathname)) ?? [];
  if (!id) {
    return null;
  }
  const params = { key: `room:${id}`, list: LIST, addresses: { room: `${LIST}/${id}` }, id };

  return { definition: id === 'new' ? newRoomPanel : roomPanel, params, step: 'room' };
}
