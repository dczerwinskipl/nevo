import {
  Button,
  Dialog,
  DialogBody,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  Typography,
} from '@nevo/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { changeAccount } from './api';
import type { User } from './data';
import { useNotify } from './notify';
import { ActionError } from './parts';

export type UserAction = Parameters<typeof changeAccount>[0];

/** What makes sense for this user now. An invitation is a password reset that the user has not answered yet. */
export function actionsFor(user: User): UserAction[] {
  if (user.status === 'inactive') {
    return ['reactivate', 'delete'];
  }

  return [
    'reset-password',
    ...(user.mfa ? (['reset-mfa'] as const) : []),
    ...(user.status === 'invited' ? [] : (['revoke-sessions'] as const)),
    'deactivate',
    'delete',
  ];
}

/** The texts of an action: `action.<key>` is its name, `confirm.<key>` its question. */
export const actionKey = (action: UserAction, user: User) =>
  action !== 'reset-password'
    ? action
    : user.status === 'invited'
      ? 'invite'
      : user.status === 'locked'
        ? 'unlock'
        : action;

/** What an action does is said here, when it is about to happen, not on the page. */
export function UserActionDialog({
  action,
  onClose,
  onDone,
  user,
}: {
  action?: UserAction;
  onClose: () => void;
  onDone?: (action: UserAction) => void;
  user?: User;
}) {
  return (
    <Dialog open={Boolean(action && user)} onOpenChange={(open) => !open && onClose()}>
      {action && user ? (
        <Question action={action} user={user} onClose={onClose} onDone={onDone} />
      ) : null}
    </Dialog>
  );
}

function Question({
  action,
  onClose,
  onDone,
  user,
}: {
  action: UserAction;
  onClose: () => void;
  onDone?: (action: UserAction) => void;
  user: User;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const queries = useQueryClient();
  const key = actionKey(action, user);
  const change = useMutation({
    mutationFn: () => changeAccount(action, user.id),
    onSuccess: async () => {
      onClose();
      onDone?.(action);
      notify(t(`done.${key}`, { name: user.name, email: user.email }));
      await queries.invalidateQueries();
    },
  });

  return (
    <DialogContent labels={{ close: t('close') }}>
      <DialogHeader>
        <DialogTitle>{t(`confirm.${key}.title`)}</DialogTitle>
        <DialogDescription>{t(`confirm.${key}.description`)}</DialogDescription>
      </DialogHeader>
      <DialogBody>
        <div className="grid gap-4">
          <Typography className="[overflow-wrap:anywhere]" variant="body-md">
            {action === 'reset-password' ? user.email : user.name}
          </Typography>
          <ActionError error={change.error} />
        </div>
      </DialogBody>
      <DialogFooter>
        <Button variant="secondary" onClick={onClose}>
          {t('cancel')}
        </Button>
        <Button
          disabled={change.isPending}
          variant={action === 'delete' ? 'destructive' : 'primary'}
          onClick={() => change.mutate()}
        >
          {t(`confirm.${key}.submit`)}
        </Button>
      </DialogFooter>
    </DialogContent>
  );
}
