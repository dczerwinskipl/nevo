import { AppContent, AppWorkspaceBody, useWorkspaceCapabilities } from '@nevo/ui';
import type { ReactNode } from 'react';

/**
 * The content of a panel with the bar of actions under it. Beside the list the content scrolls between the heading and
 * the bar; on a phone Nevo UI scrolls the whole page, and the bar holds itself at the lower edge.
 */
export function PanelBody({ children, bar }: { children?: ReactNode; bar?: ReactNode }) {
  const { supportsSplit } = useWorkspaceCapabilities();

  return supportsSplit ? (
    <div className="flex h-full min-h-0 flex-col" data-panel>
      <div className="min-h-0 flex-1">
        <AppContent>
          <AppWorkspaceBody contentClassName="py-4" scroll="area">
            {children}
          </AppWorkspaceBody>
        </AppContent>
      </div>
      {bar}
    </div>
  ) : (
    <div data-panel>
      <div className="p-4">{children}</div>
      {bar}
    </div>
  );
}
