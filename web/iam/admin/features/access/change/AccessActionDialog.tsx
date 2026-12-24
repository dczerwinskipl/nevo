import type { User } from '../../users/read-model';
import type { AskedAccess } from './AccessMenu';
import { RemoveAccessDialog } from './RemoveAccessDialog';
import { ScopeDialog } from './ScopeDialog';

/** The dialog of what was chosen in `AccessMenu`. */
export function AccessActionDialog({
  action,
  ...rest
}: AskedAccess & {
  onClose: () => void;
  user: User;
}) {
  return action === 'scope' ? <ScopeDialog {...rest} /> : <RemoveAccessDialog {...rest} />;
}
