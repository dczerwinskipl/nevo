import { useSecondaryLeaveGuard, useSecondaryStack } from '@nevo/ui';
import { useRouter } from '@tanstack/react-router';
import { useContext, useEffect, type ReactNode } from 'react';

import { StepContext } from '../../step/useStep';
import { PanelContext, withoutSlash, type PanelParams } from '../panel';
import { PanelFlowContext } from './model';

export interface PanelStepProps {
  children: ReactNode;
  params: PanelParams;
  step: string;
  /** The first step of the panel. */
  first: string;
}

/**
 * Keeps the step that Nevo UI shows and the address together, both ways. Nevo UI does not say from outside which step is
 * shown, and on a phone keeps the former one for the time of the transition: that a step appears or goes means nothing.
 * The panel goes on or back when the address does; the arrow and the cross are noticed by the question Nevo UI asks
 * before it leaves a step.
 */
export function PanelStep({ children, params, step, first }: PanelStepProps) {
  const router = useRouter();
  const flow = useContext(PanelFlowContext);
  const { navTo, back } = useSecondaryStack<Record<string, object>>();
  const target = flow?.target;
  const wanted = target?.params.key === params.key ? target.step : undefined;

  useSecondaryLeaveGuard(() => {
    // Otherwise the address has moved already, and the panel is only following it.
    if (withoutSlash(router.latestLocation.pathname) === params.addresses[step]) {
      flow?.leave({ params, former: step === first ? undefined : params.addresses[first] });
    }

    return true;
  });

  // A step that is not in front is refused by Nevo UI, so only the one in front moves the panel.
  useEffect(() => {
    if (!wanted || wanted === step || flow?.leaving.current) {
      return;
    }
    void (step === first ? navTo(wanted) : back());
    // Only the address moves the panel; the rest is new with every rendering.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [wanted]);

  return (
    <PanelContext value={params}>
      <StepContext value={`${params.key}/${step}`}>{children}</StepContext>
    </PanelContext>
  );
}
