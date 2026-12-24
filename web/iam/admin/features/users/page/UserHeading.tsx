import { Badge, Button, Typography } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { Avatar } from '../../../shared/Avatar';
import { Heading } from '../../../shared/page/Section';
import { actionKey, actionsFor, type UserAction } from '../action/actions';
import { statusTone } from '../status';
import type { User } from '../read-model';
import { StatusReason } from './StatusReason';

/** Who this is, what is wrong and the way to fix it, in one place above every tab. */
export function UserHeading({ onAction, user }: { onAction: (action: UserAction) => void; user: User }) {
  const { t } = useTranslation();
  const main = user.status === 'inactive' ? 'reactivate' : 'reset-password';

  return (
    <Heading
      action={
        actionsFor(user).includes(main) ? (
          <Button
            variant={user.status === 'locked' || user.status === 'inactive' ? 'primary' : 'secondary'}
            onClick={() => onAction(main)}
          >
            {t(`action.${actionKey(main, user)}`)}
          </Button>
        ) : undefined
      }
      lead={<Avatar name={user.name} size="lg" />}
      name={user.name}
      summary={
        <div className="flex flex-wrap items-center gap-x-2.5 gap-y-1.5">
          <Badge tone={statusTone[user.status]}>{t(`status.${user.status}`)}</Badge>
          <Typography as="div" variant="body-sm">
            <StatusReason user={user} />
          </Typography>
        </div>
      }
    />
  );
}
