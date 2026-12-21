export type NotificationType = 0 | 1 | 2 | 3 | 4 | 5;

export const NotificationTypes = {
  General: 0 as NotificationType,
  OverdueLoan: 1 as NotificationType,
  MaintenanceDue: 2 as NotificationType,
  CoverageExpiring: 3 as NotificationType,
  LowStock: 4 as NotificationType,
  HouseholdDigest: 5 as NotificationType,
} as const;

export interface UserNotificationDto {
  readonly id: string;
  readonly type: NotificationType;
  readonly title: string;
  readonly body: string;
  readonly actionUrl: string | null;
  readonly isRead: boolean;
  readonly readAt: string | null;
  readonly createdAt: string;
}

export interface NotificationFeedDto {
  readonly unreadCount: number;
  readonly items: readonly UserNotificationDto[];
}

export interface UnreadCountDto {
  readonly unreadCount: number;
}

export interface UserNotificationPreferenceDto {
  readonly notifyOnOverdueLoans: boolean;
  readonly notifyOnMaintenanceDue: boolean;
  readonly notifyOnExpiringCoverages: boolean;
  readonly notifyOnLowStock: boolean;
  readonly notifyOnDigests: boolean;
  readonly enableWebPush: boolean;
  readonly quietHoursStartUtc: number | null;
  readonly quietHoursEndUtc: number | null;
  readonly timeZoneId?: string | null;
}

export type UpdateNotificationPreferencesRequest = UserNotificationPreferenceDto;
