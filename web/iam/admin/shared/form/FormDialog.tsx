import {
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

import { ActionError } from './ActionError';

/** Everything a dialog with a form does besides its fields: send, say what went wrong, close, refresh. */
export function FormDialog<Result>({
  children,
  danger = false,
  description,
  errorTitle,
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
  /** When a part of it was saved. */
  errorTitle?: string;
  onClose: () => void;
  /** Gets what `submit` returned. */
  onDone?: (result: Result) => void;
  ready?: boolean;
  submit: () => Promise<Result>;
  submitLabel: string;
  title: string;
}) {
  const { t } = useTranslation();
  const queries = useQueryClient();
  const send = useMutation({
    mutationFn: submit,
    onSuccess: async (result) => {
      onClose();
      onDone?.(result);
      await queries.invalidateQueries();
    },
  });
  const onSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    send.mutate();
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
                <ActionError error={send.error} title={errorTitle} />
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
