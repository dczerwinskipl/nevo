import {
  Alert,
  Button,
  Dialog,
  DialogBody,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@nevo/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { FormEvent, ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { reasonOf, statusOf } from './api/http';

/** Everything a dialog with a form does besides its fields: send, say what went wrong, close, refresh. */
export function FormDialog({
  children,
  danger = false,
  description,
  onClose,
  onDone,
  ready = true,
  submit,
  submitLabel,
  title,
}: {
  children?: ReactNode;
  danger?: boolean;
  description?: string;
  onClose: () => void;
  onDone?: () => void;
  ready?: boolean;
  submit: (form: FormData) => Promise<unknown>;
  submitLabel: string;
  title: string;
}) {
  const { t } = useTranslation();
  const queries = useQueryClient();
  const send = useMutation({
    mutationFn: submit,
    onSuccess: async () => {
      onClose();
      onDone?.();
      await queries.invalidateQueries();
    },
  });
  const onSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    send.mutate(new FormData(event.currentTarget));
  };

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent labels={{ close: t('close') }}>
        <form className="contents" onSubmit={onSubmit}>
          <DialogHeader>
            <DialogTitle>{title}</DialogTitle>
            {description ? <DialogDescription>{description}</DialogDescription> : null}
          </DialogHeader>
          {children || send.error ? (
            <DialogBody>
              <div className="grid gap-5">
                <ActionError error={send.error} />
                {children}
              </div>
            </DialogBody>
          ) : null}
          <DialogFooter>
            <Button type="button" variant="secondary" onClick={onClose}>
              {t('cancel')}
            </Button>
            <Button
              disabled={send.isPending || !ready}
              type="submit"
              variant={danger ? 'destructive' : 'primary'}
            >
              {submitLabel}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}

/** Why a dialog could not do what was asked. */
export function ActionError({ error }: { error: Error | null }) {
  const { t } = useTranslation();
  const reason = error && reasonOf(error);

  return error ? (
    <Alert role="alert" title={t('error.action')} tone="danger">
      {statusOf(error) === 403
        ? t('error.forbiddenHint')
        : reason?.startsWith('The redirect URI')
          ? t('error.redirect')
          : reason?.endsWith('is already registered.')
            ? t('error.taken')
            : reason}
    </Alert>
  ) : null;
}
