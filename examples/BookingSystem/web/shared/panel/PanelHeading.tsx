import { useWorkspaceLayout, WorkspaceHeaderIdentity } from '@nevo/ui';

import { useHotel, useHotelLabel } from '../hotel';

/** The heading of a panel. A panel that fills a phone covers the page, so it names the hotel itself. */
export function PanelHeading({ title, hotelLine }: { title: string; hotelLine: boolean }) {
  const { hotelId, name, several } = useHotel();
  const label = useHotelLabel();
  const stacked = useWorkspaceLayout().mode === 'stacked';
  const subtitle = hotelLine && several && stacked && hotelId ? label(hotelId, name) : undefined;

  return <WorkspaceHeaderIdentity headingLevel={2} subtitle={subtitle} title={title} />;
}
