import {
  Alert,
  AppContent,
  AppContentContainer,
  AppWorkspace,
  AppWorkspaceBody,
  BreadcrumbItem,
  Breadcrumbs,
  Button,
  Skeleton,
  useWorkspaceCapabilities,
  WorkspaceHeader,
  type WorkspaceHeaderProps,
} from '@nevo/ui';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { reasonOf, statusOf } from './api/http';

/** Every page: a header over one sheet, which stops growing at the width set in `app.css`. */
export function Page({
  back,
  children,
  contentClassName,
  error,
  header,
  onRetry,
}: {
  back?: { label: string; onBack: () => void };
  children: ReactNode;
  contentClassName?: string;
  error?: Error | null;
  header: WorkspaceHeaderProps;
  onRetry?: () => unknown;
}) {
  const { t } = useTranslation();
  return (
    <AppWorkspace fit="bounded" labels={{ openNavigation: t('navigation.open') }}>
      <AppWorkspace.Primary
        back={back}
        header={
          <WorkspaceHeader labels={{ moreActions: t('actions'), menuActions: t('actions') }} {...header} />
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

export function LoadError({ error, onRetry }: { error: Error; onRetry?: () => unknown }) {
  const { t } = useTranslation();
  const forbidden = statusOf(error) === 403;

  return (
    <Alert
      actions={
        onRetry && !forbidden ? (
          <Button size="sm" variant="secondary" onClick={() => void onRetry()}>
            {t('retry')}
          </Button>
        ) : undefined
      }
      role="alert"
      title={t(forbidden ? 'error.forbidden' : 'error.load')}
      tone="danger"
    >
      {forbidden ? t('error.forbiddenHint') : reasonOf(error)}
    </Alert>
  );
}

/** Wide screens name the way back in the trail, stacked ones have the workspace's back button. */
export function useTrail(parent: string, onParent: () => void, current = '…'): ReactNode {
  const { t } = useTranslation();
  const { supportsSplit } = useWorkspaceCapabilities();

  return supportsSplit ? (
    <Breadcrumbs label={t('location')}>
      <BreadcrumbItem onPress={onParent}>{parent}</BreadcrumbItem>
      <BreadcrumbItem current>{current}</BreadcrumbItem>
    </Breadcrumbs>
  ) : undefined;
}

/** The first label starts on the line of the headings below it. */
export const tabListClass =
  'mx-[calc(var(--app-body-padding-inline)*-1)] w-auto max-w-none px-[calc(var(--app-body-padding-inline)-var(--spacing-control-padding-default)-2px)]';

/** The place of rows that are on their way. */
export function LoadingRows({ rows = 5 }: { rows?: number }) {
  const { t } = useTranslation();

  return (
    <div aria-label={t('loading')} className="grid gap-6 py-3" role="status">
      {Array.from({ length: rows }, (_, index) => (
        <div className="flex items-center gap-3" key={index}>
          <Skeleton className="size-9 rounded-full" />
          <div className="grid flex-1 gap-2">
            <Skeleton className="h-3.5 w-40" />
            <Skeleton className="h-3 w-56 max-w-full" />
          </div>
        </div>
      ))}
    </div>
  );
}
