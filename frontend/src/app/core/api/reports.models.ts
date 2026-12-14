import { AllRequestsSummary, Priority, RequestStatus, SlaState } from './requests.models';

export interface StatusCount {
  status: RequestStatus;
  count: number;
}

export interface PriorityCount {
  priority: Priority;
  count: number;
}

export interface Outage {
  id: number;
  reference: string;
  title: string;
  subCategoryId: number;
  priority: Priority;
  assigneeName: string | null;
  slaState: SlaState;
  remainingMinutes: number;
}

export interface Workload {
  assigneeId: number;
  fullName: string;
  isAvailable: boolean;
  open: number;
  overdue: number;
}

export interface ExpiringVpn {
  requestId: number;
  reference: string;
  requesterName: string;
  title: string;
  /** A date without a time, "2026-12-18". */
  expiryDate: string;
  daysLeft: number;
}

export interface Dashboard {
  generatedAt: string;
  counts: AllRequestsSummary;
  byStatus: StatusCount[];
  openByPriority: PriorityCount[];
  openOutages: Outage[];
  resolvedOutages: number;
  workload: Workload[];
  expiringVpn: ExpiringVpn[];
  vpnExpiringWithinDays: number;
  averageResolveMinutes: number | null;
  averageResolveWindowDays: number;
  approvalReminderAfterWorkingDays: number;
  satisfaction: Satisfaction;
}

/** How Requesters rated the requests they had resolved in the last days. The average is null until someone rates. */
export interface Satisfaction {
  average: number | null;
  count: number;
  windowDays: number;
}

export type ReportGranularity = 'Day' | 'Week';

export interface VolumeQuery {
  from: string | null;
  to: string | null;
  granularity: ReportGranularity;
}

export interface VolumePoint {
  periodStart: string;
  created: number;
  resolved: number;
}

export interface SubCategoryVolume {
  subCategoryId: number;
  name: string;
  created: number;
  resolvedOfCreated: number;
  completionPercent: number | null;
  averageResolveMinutes: number | null;
}

export interface VolumeReport {
  from: string;
  to: string;
  granularity: ReportGranularity;
  created: number;
  resolved: number;
  completionPercent: number | null;
  averageResolveMinutes: number | null;
  points: VolumePoint[];
  bySubCategory: SubCategoryVolume[];
}
