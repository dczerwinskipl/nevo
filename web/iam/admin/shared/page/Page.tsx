import {
  AppContent,
  AppContentContainer,
  AppWorkspace,
  AppWorkspaceBody,
  useWorkspaceCapabilities,
  WorkspaceHeader,
  type WorkspaceHeaderProps,
} from '@nevo/ui';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { LoadError } from './LoadError';
import { Trail, type TrailProps } from './Trail';

export interface PageProps {
  back?: { label: string; onBack: () => void };
  children: ReactNode;
  contentClassName?: string;
  error?: Error | null;
  header: Omit<WorkspaceHeaderProps, 'identityContent'>;
  onRetry?: () => unknown;
  trail?: TrailProps;
}

/** Every page: a header over one sheet, which stops growing at the width set in `app.css`. */
export function Page({ back, children, contentClassName, error, header, onRetry, trail }: PageProps) {
  const { t } = useTranslation();
  const { supportsSplit } = useWorkspaceCapabilities();

  return (
    <AppWorkspace fit="bounded" labels={{ openNavigation: t('navigation.open') }}>
      <AppWorkspace.Primary
        back={back}
        header={
          <WorkspaceHeader
            // Wide screens name the way back in the trail, stacked ones have the workspace's back button.
            identityContent={trail && supportsSplit ? <Trail {...trail} /> : undefined}
            labels={{ moreActions: t('actions'), menuActions: t('actions') }}
            {...header}
          />
        }
      >
        <AppContent>
          <AppWorkspaceBody contentClassName={contentClassName} scroll="area">
            <AppContentContainer className="@container/page" size="full">
              {error ? <LoadError error={error} onRetry={onRetry} /> : children}
            </AppContentContainer>
          </AppWorkspaceBody>
        </AppContent>
      </AppWorkspace.Primary>
    </AppWorkspace>
  );
}
