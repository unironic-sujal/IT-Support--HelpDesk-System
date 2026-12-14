/** The notification bell: lines about requests the signed-in person is part of. */

export interface AppNotification {
  id: number;
  type: string;
  title: string;
  body: string | null;
  requestId: number | null;
  reference: string | null;
  requestTitle: string | null;
  createdAt: string;
  isRead: boolean;
}

export type NotificationTab = 'all' | 'unread';

export const NOTIFICATION_PAGE_SIZE = 20;

/** How many unread lines the badge shows before it says "99+". */
export const BADGE_LIMIT = 99;

export function badgeText(count: number): string {
  return count > BADGE_LIMIT ? `${BADGE_LIMIT}+` : String(count);
}
