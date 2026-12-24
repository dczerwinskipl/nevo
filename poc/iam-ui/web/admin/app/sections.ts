import type { IconGlyph } from '@nevo/ui';
import { AppWindow, ScrollText, Shield } from 'lucide-react';

import { may, type Right } from '../shared/rights';

const sections = [
  { to: '/users', label: 'users', icon: 'users', needs: ['users'] },
  { to: '/applications', label: 'applications', icon: AppWindow, needs: ['applications'] },
  { to: '/roles', label: 'roles', icon: Shield, needs: ['roles', 'permissions'] },
  { to: '/events', label: 'events', icon: ScrollText, needs: ['events'] },
] as const satisfies readonly {
  to: string;
  label: string;
  icon: IconGlyph;
  needs: readonly Right[];
}[];

/** What the signed-in user can open. */
export const openSections = () => sections.filter(({ needs }) => may(...needs));
