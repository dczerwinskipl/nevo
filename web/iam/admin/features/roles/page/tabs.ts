export const roleTabs = ['permissions', 'users'] as const;

export type RoleTab = (typeof roleTabs)[number];
