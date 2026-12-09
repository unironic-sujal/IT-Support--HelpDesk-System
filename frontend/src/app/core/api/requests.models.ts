export type Priority = 'Critical' | 'High' | 'Medium' | 'Low';
export type RequestStatus = 'New' | 'InProgress' | 'BlockedWaitingForApproval' | 'Resolved';
export type FieldRule = 'Hidden' | 'Optional' | 'Required';
export type DeviceType = 'Laptop' | 'Desktop' | 'Monitor' | 'Printer' | 'Mobile' | 'Other';

export const DEVICE_TYPES: DeviceType[] = ['Laptop', 'Desktop', 'Monitor', 'Printer', 'Mobile', 'Other'];

export interface SubCategory {
  id: number;
  name: string;
  description: string;
  defaultPriority: Priority;
  requiresApproval: boolean;
  assetTagRule: FieldRule;
  deviceTypeRule: FieldRule;
  requiresTargetSystem: boolean;
  requiresVpnDetails: boolean;
}

export interface CreateRequestPayload {
  title: string;
  description: string;
  subCategoryId: number;
  assetTag: string | null;
  deviceType: DeviceType | null;
  targetSystem: string | null;
}

export interface RequestListItem {
  id: number;
  reference: string;
  title: string;
  subCategory: string;
  priority: Priority;
  status: RequestStatus;
  assigneeName: string | null;
  createdAt: string;
}

export interface RequestDetail {
  id: number;
  reference: string;
  title: string;
  description: string;
  category: string;
  subCategory: string;
  priority: Priority;
  status: RequestStatus;
  holdReason: string | null;
  requesterName: string;
  assigneeName: string | null;
  assetTag: string | null;
  deviceType: DeviceType | null;
  targetSystem: string | null;
  createdAt: string;
  updatedAt: string;
  resolvedAt: string | null;
}

export interface HistoryEntry {
  id: number;
  eventType: string;
  oldValue: string | null;
  newValue: string | null;
  reason: string | null;
  actorName: string;
  createdAt: string;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}