import { defineSecondaryStack } from '@nevo/ui';
import type { ComponentType } from 'react';

import type { PanelDefinition, PanelParams } from '../panel';
import { PanelHeading } from '../PanelHeading';
import { PanelStep } from './PanelStep';

export interface StepDefinition {
  /** The heading, as a hook: it may be a text or the name of what is shown. */
  useTitle: (params: PanelParams) => string;
  content: ComponentType<{ params: PanelParams }>;
}

/** A panel beside a list: its steps, the first one named. `hotelLine`: a phone names the chosen hotel under the title. */
export function definePanel({
  id,
  first,
  steps,
  hotelLine = true,
}: {
  id: string;
  first: string;
  steps: Record<string, StepDefinition>;
  hotelLine?: boolean;
}): PanelDefinition {
  return defineSecondaryStack<PanelParams, PanelParams, Record<string, object>>({
    id,
    initial: first,
    useData: (params) => ({ status: 'ready', data: params }),
    screens: Object.fromEntries(
      Object.entries(steps).map(([step, { useTitle, content: Content }]) => {
        const Header = ({ data }: { data: PanelParams }) => (
          <PanelHeading hotelLine={hotelLine} title={useTitle(data)} />
        );
        const Screen = ({ data }: { data: PanelParams }) => (
          <PanelStep first={first} params={data} step={step}>
            <Content params={data} />
          </PanelStep>
        );

        return [step, { title: step, header: Header, component: Screen }];
      }),
    ),
  });
}
