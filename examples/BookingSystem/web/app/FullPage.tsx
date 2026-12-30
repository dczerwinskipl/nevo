import {
  AppContent,
  AppContentContainer,
  AppWorkspace,
  AppWorkspaceBody,
  Button,
  EmptyState,
  Skeleton,
  WorkspaceHeader,
  type IconGlyph,
} from '@nevo/ui';
import { Hotel, Lock, TriangleAlert } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { signOut } from '../shared/session';
import type { ApplicationState } from './applicationState';

type Kind = Exclude<ApplicationState['kind'], 'open'>;

const PAGES: Record<Kind, { icon: IconGlyph; title: string; description: string; retry: boolean }> = {
  'no-access': { icon: Lock, title: 'noAccess.title', description: 'noAccess.hint', retry: false },
  'rights-unchecked': { icon: TriangleAlert, title: 'unchecked.title', description: 'unchecked.hint', retry: true },
  'hotels-unreadable': { icon: TriangleAlert, title: 'hotelsUnreadable', description: '', retry: true },
  'no-hotels': { icon: Hotel, title: 'hotels.none', description: '', retry: false },
};

function Frame({ children }: { children: ReactNode }) {
  const { t } = useTranslation();

  return (
    <AppWorkspace fit="bounded" labels={{ openNavigation: t('openNavigation') }}>
      <AppWorkspace.Primary header={<WorkspaceHeader title={t('product')} />}>
        <AppContent>
          <AppWorkspaceBody contentClassName="py-4" scroll="area">
            <AppContentContainer className="h-full" size="full">
              {children}
            </AppContentContainer>
          </AppWorkspaceBody>
        </AppContent>
      </AppWorkspace.Primary>
    </AppWorkspace>
  );
}

/** Instead of the places, when there is none to show: why, and the ways out. */
export function FullPage({ kind, onRetry }: { kind: Kind; onRetry: () => void }) {
  const { t } = useTranslation();
  const { icon, title, description, retry } = PAGES[kind];

  return (
    <Frame>
      <EmptyState
        actions={
          <>
            {retry ? <Button onClick={onRetry}>{t('retry')}</Button> : null}
            <Button variant="secondary" onClick={signOut}>
              {t('account.signOut')}
            </Button>
          </>
        }
        description={description ? t(description) : undefined}
        icon={icon}
        title={t(title)}
        variant="pane"
      />
    </Frame>
  );
}

export function LoadingPage() {
  return (
    <Frame>
      <div aria-busy className="grid gap-6 py-4">
        <Skeleton className="h-4 w-3/5" />
        <Skeleton className="h-4 w-2/5" />
        <Skeleton className="h-4 w-1/2" />
      </div>
    </Frame>
  );
}
