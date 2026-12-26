import {
  Alert,
  AppContent,
  AppContentContainer,
  AppWorkspace,
  AppWorkspaceBody,
  BreadcrumbItem,
  Breadcrumbs,
  Button,
  Typography,
  useWorkspaceCapabilities,
  WorkspaceHeader,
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
  /** The page this one belongs to: the way back, and on a wide screen the first step of the trail. */
  parent?: { name: string; back: string; onOpen: () => void };
  title: string;
}

/** Every page: a header over one sheet. With several hotels a narrow window names the chosen one under the title. */
export function Page({ actions, allHotels = false, children, parent, title }: PageProps) {
  const { t } = useTranslation();
  const { hotelId, name, several, retryRights } = useHotel();
  const label = useHotelLabel();
  const inDrawer = useNavigationInDrawer();
  // Stacked layouts have the workspace's back button, split ones have only the trail.
  const { supportsSplit } = useWorkspaceCapabilities();

  const hotelLine = !allHotels && several && inDrawer && hotelId ? label(hotelId, name) : undefined;

  return (
    <AppWorkspace fit="bounded" labels={{ openNavigation: t('openNavigation') }}>
      <AppWorkspace.Primary
        back={parent && { label: parent.back, onBack: parent.onOpen }}
        header={
          <WorkspaceHeader
            actions={actions}
            identityContent={
              parent && supportsSplit ? (
                <div className="min-w-0">
                  <Breadcrumbs label={t('location')}>
                    <BreadcrumbItem onPress={parent.onOpen}>{parent.name}</BreadcrumbItem>
                    <BreadcrumbItem current>{title}</BreadcrumbItem>
                  </Breadcrumbs>
                  {/* The trail takes the place of the heading, which focus and screen readers still need. */}
                  <h1 className="sr-only">{title}</h1>
                  {/* The trail replaces the subtitle too, and the navigation closes while there is still room for a trail. */}
                  {hotelLine ? (
                    <Typography as="p" className="truncate text-content-secondary" variant="body-sm">
                      {hotelLine}
                    </Typography>
                  ) : null}
                </div>
              ) : undefined
            }
            subtitle={hotelLine}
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
