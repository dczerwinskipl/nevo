import { Toast, ToastClose, ToastIcon, ToastProvider, ToastTitle, ToastViewport } from '@nevo/ui';
import { createContext, type ReactNode, useContext, useState } from 'react';
import { useTranslation } from 'react-i18next';

/** Without a message it takes the last one away, for example from above buttons that have just appeared. */
const Notify = createContext<(message?: string) => void>(() => undefined);

export const useNotify = () => useContext(Notify);

/** One message at a time: the newest replaces the previous one. Every message says that something was done. */
export function NotifyProvider({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  const [current, setCurrent] = useState<{ id: number; message?: string }>();
  const [notify] = useState(
    () => (message?: string) =>
      setCurrent((last) => (last || message ? { id: (last?.id ?? 0) + 1, message } : undefined)),
  );

  return (
    <Notify value={notify}>
      <ToastProvider label={t('notification')}>
        {children}
        {current?.message ? (
          <Toast key={current.id} type="background">
            <ToastIcon name="circle-check" tone="success" />
            <ToastTitle>{current.message}</ToastTitle>
            <ToastClose dismissLabel={t('dismiss')} />
          </Toast>
        ) : null}
        <ToastViewport />
      </ToastProvider>
    </Notify>
  );
}

/** Copies a value and says so. */
export function useCopy() {
  const { t } = useTranslation();
  const notify = useNotify();

  return async (name: string, text: string) => {
    await navigator.clipboard.writeText(text);
    notify(t('done.copy', { name }));
  };
}
