import {
  Alert,
  AppContent,
  AppContentContainer,
  AppWorkspace,
  AppWorkspaceBody,
  Button,
  WorkspaceHeader,
} from '@nevo/ui';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel } from '../hotel';
import { useNavigationInDrawer } from './useNavigationInDrawer';

export interface PageProps {
  back?: { label: string; onBack: () => void };
  children?: ReactNode;
  /** The page is not about the chosen hotel. */
  allHotels?: boolean;
  title: string;
}

/** Every page: a header over one sheet. With several hotels a narrow window names the chosen one under the title. */
export function Page({ allHotels = false, back, children, title }: PageProps) {
  const { t } = useTranslation();
  const { hotelId, name, several, retryRights } = useHotel();
  const label = useHotelLabel();
  const inDrawer = useNavigationInDrawer();

  return (
    <AppWorkspace fit="bounded" labels={{ openNavigation: t('openNavigation') }}>
      <AppWorkspace.Primary
        back={back}
        header={
          <WorkspaceHeader
            subtitle={!allHotels && several && inDrawer && hotelId ? label(hotelId, name) : undefined}
            title={title}
          />
        }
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
