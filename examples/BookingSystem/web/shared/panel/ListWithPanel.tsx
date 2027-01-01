import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';

import { Page, type PageProps } from '../page/Page';
import { FailureList } from './FailureList';
import { usePanelTarget } from './nevo/PanelProvider';
import { useFocusAfterMove } from './nevo/useFocusAfterMove';
import { usePanelWidth } from './nevo/usePanelWidth';
import type { PanelTarget } from './panel';
import { watchPresses } from './presses';

/**
 * The one layout of all places: a list, and beside it one panel with an address of its own. The list is not built again
 * when a panel opens.
 */
export function ListWithPanel({ panel, children, ...page }: PageProps & { panel: PanelTarget | null }) {
  const { t } = useTranslation();
  usePanelTarget(panel);
  useFocusAfterMove(panel);
  const width = usePanelWidth();
  // The click that opens a panel counts for its bar of actions, so they are watched from here.
  useEffect(watchPresses, []);
  // The arrow goes to the former step, in the first one to the list.
  const back = t('panel.back', { name: panel?.parent ? t(panel.parent.name) : page.title });

  return (
    <Page
      {...page}
      panel={{
        ...width,
        labels: {
          backToPrimary: back,
          backToParent: () => back,
          closeSecondary: t('panel.close'),
          resizeSecondary: t('panel.width'),
        },
      }}
    >
      <FailureList />
      {children}
    </Page>
  );
}
