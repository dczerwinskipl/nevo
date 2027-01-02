import { Toast, ToastClose, ToastIcon, ToastProvider, ToastTitle, ToastViewport } from '@nevo/ui';
import { createContext, type ReactNode, useContext, useState } from 'react';
import { useTranslation } from 'react-i18next';

const Notify = createContext<(message: string) => void>(() => undefined);

export const useNotify = () => useContext(Notify);

/** One short message at a time, the newest. Every message says that something was done, never that it failed. */
export function NotifyProvider({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  const [current, setCurrent] = useState<{ id: number; message: string }>();
  const [notify] = useState(
    () => (message: string) => setCurrent((last) => ({ id: (last?.id ?? 0) + 1, message })),
  );

  return (
    <Notify value={notify}>
      <ToastProvider label={t('notification')}>
        {children}
        {current ? (
          <Toast key={current.id} type="background">
            <ToastIcon name="circle-check" tone="success" />
            <ToastTitle>{current.message}</ToastTitle>
            <ToastClose dismissLabel={t('dismiss')} />
          </Toast>
        ) : null}
        {/* Placed below the header so short messages never cover the panel ActionBar at the bottom.
            Workaround until Nevo UI has a setting for the place of ToastViewport:
            https://github.com/dczerwinskipl/nevo-specflow/issues/580 */}
        <ToastViewport className="bottom-auto top-14" />
      </ToastProvider>
    </Notify>
  );
}
