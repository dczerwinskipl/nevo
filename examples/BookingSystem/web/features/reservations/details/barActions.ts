import type { TFunction } from 'i18next';

import type { BarAction } from '../../../shared/panel/ActionBar';
import type { PanelAction } from './panelState';

export interface BarContext {
  t: TFunction;
  /** Why no new dates can be chosen. */
  outOfUse: boolean;
  /** Whether the room of an expired proposal is still being checked. */
  checking?: boolean;
  onConfirm: (button: PanelAction) => void;
  onReserveAgain: () => void;
  onDates: () => void;
  onKeepPresent: () => void;
  onCancel: () => void;
  onCheck: () => void;
  onNewInDates: () => void;
}

/** The buttons of the panel for what its state offers. */
export function barActionsOf(actions: readonly PanelAction[], context: BarContext): BarAction[] {
  const { t, outOfUse } = context;
  const buttons: Record<PanelAction, () => BarAction> = {
    confirm: () => ({
      id: 'confirm',
      label: t('reservation.confirm'),
      busyLabel: t('reservation.confirming'),
      onPress: () => context.onConfirm('confirm'),
    }),
    confirmNew: () => ({
      id: 'confirmNew',
      label: t('dates.confirmNew'),
      busyLabel: t('reservation.confirming'),
      onPress: () => context.onConfirm('confirmNew'),
    }),
    tryConfirm: () => ({
      id: 'tryConfirm',
      label: t('reservation.tryConfirm'),
      busyLabel: t('reservation.confirming'),
      onPress: () => context.onConfirm('tryConfirm'),
    }),
    reserveAgain: () => ({
      id: 'reserveAgain',
      label: t('reservation.reserveAgain'),
      busyLabel: t('reservation.reserving'),
      onPress: context.onReserveAgain,
    }),
    check: () => ({ id: 'check', label: t('retry'), onPress: context.onCheck }),
    changeDates: () => ({
      id: 'changeDates',
      label: t('reservation.changeDates'),
      variant: 'secondary',
      half: true,
      disabled: outOfUse,
      reason: outOfUse ? t('reservation.outOfUseNoDates') : undefined,
      onPress: context.onDates,
    }),
    chooseNewDates: () => ({
      id: 'chooseNewDates',
      label: t('dates.chooseNew'),
      disabled: outOfUse || context.checking === true,
      reason: outOfUse ? t('reservation.outOfUseNoDates') : undefined,
      onPress: context.onDates,
    }),
    keepPresent: () => ({
      id: 'keepPresent',
      label: t('dates.keepPresent'),
      variant: 'secondary',
      onPress: context.onKeepPresent,
    }),
    cancel: () => ({
      id: 'cancel',
      label: t('reservation.cancel'),
      busyLabel: t('reservation.cancelling'),
      variant: 'secondary',
      half: true,
      onPress: context.onCancel,
      question: {
        text: t('reservation.cancelQuestion'),
        confirm: t('reservation.cancel'),
        keep: t('reservation.keep'),
      },
    }),
    newInDates: () => ({
      id: 'newInDates',
      label: t('reservation.newInDates'),
      variant: 'secondary',
      onPress: context.onNewInDates,
    }),
  };

  return actions.map((action) => buttons[action]());
}
