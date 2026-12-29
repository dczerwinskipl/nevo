import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';

import { Page, type PageProps } from '../page/Page';
import { FailureList } from './FailureList';
import { PanelFlowContext, type PanelTarget } from './panel';
import { watchPresses } from './presses';
import { useFocusAfterMove } from './useFocusAfterMove';
import { usePanelByAddress } from './usePanelByAddress';
import { usePanelWidth } from './usePanelWidth';

/**
 * The one layout of all places: a list, and beside it one panel with an address of its own. The list is not built again
 * when a panel opens.
 */
export function ListWithPanel({ panel, children, ...page }: PageProps & { panel: PanelTarget | null }) {
  const { t } = useTranslation();
  const flow = usePanelByAddress(panel);
  useFocusAfterMove(panel);
  const width = usePanelWidth();
  // The click that opens a panel counts for its bar of actions, so they are watched from here.
  useEffect(watchPresses, []);
  // The arrow goes to the former step, in the first one to the list.
  const back = t('panel.back', { name: panel?.parent ? t(panel.parent.name as never) : page.title });

  return (
    <PanelFlowContext.Provider value={flow}>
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
    </PanelFlowContext.Provider>
  );
}
