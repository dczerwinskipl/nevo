import {
  Alert,
  AppContent,
  AppContentContainer,
  AppWorkspace,
  AppWorkspaceBody,
  Button,
  WorkspaceHeader,
  type AppWorkspaceProps,
  type WorkspaceHeaderProps,
} from '@nevo/ui';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel } from '../hotel';
import { useNavigationInDrawer } from './useNavigationInDrawer';

export interface PageProps {
  actions?: WorkspaceHeaderProps['actions'];
  children?: ReactNode;
  /** The page is not about the chosen hotel. */
  allHotels?: boolean;
  title: string;
}

/**
 * Every page: a header over one sheet, and beside it the panel that is open. With several hotels a narrow window names
 * the chosen one under the title.
 */
export function Page({
  actions,
  allHotels = false,
  children,
  panel,
  title,
}: PageProps & { panel?: Pick<AppWorkspaceProps, 'labels' | 'secondaryRatio' | 'onSecondaryRatioChange'> }) {
  const { t } = useTranslation();
  const { hotelId, name, several, retryRights } = useHotel();
  const label = useHotelLabel();
  const inDrawer = useNavigationInDrawer();

  const hotelLine = !allHotels && several && inDrawer && hotelId ? label(hotelId, name) : undefined;

  return (
    <AppWorkspace
      {...panel}
      // The list keeps its place when a panel opens beside it.
      fit="available"
      labels={{ ...panel?.labels, openNavigation: t('openNavigation') }}
      split="dynamic"
    >
      <AppWorkspace.Primary
        header={<WorkspaceHeader actions={actions} subtitle={hotelLine} title={title} />}
      >
        <AppContent>
          <AppWorkspaceBody contentClassName="py-4" scroll="area">
            <AppContentContainer className="@container/page" size="full">
              <div className="grid grid-cols-1 gap-4">
                {retryRights ? (
                  <Alert
                    actions={
                      <Button size="sm" variant="secondary" onClick={retryRights}>
                        {t('retry')}
                      </Button>
                    }
                    role="status"
                    title={t('partlyUnknown')}
                    tone="attention"
                  />
                ) : null}
                {children}
              </div>
            </AppContentContainer>
          </AppWorkspaceBody>
        </AppContent>
      </AppWorkspace.Primary>
    </AppWorkspace>
  );
}
