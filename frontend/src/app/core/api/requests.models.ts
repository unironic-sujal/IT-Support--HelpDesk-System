export type Priority = 'Critical' | 'High' | 'Medium' | 'Low';
export type RequestStatus = 'New' | 'InProgress' | 'BlockedWaitingForApproval' | 'Resolved';
export type HoldReason = 'Approval' | 'Information' | 'ThirdParty';
export type SlaState = 'OnTrack' | 'AtRisk' | 'Overdue' | 'Paused' | 'Met' | 'Breached';
export type RequestAction =
  | 'Start'
  | 'Hold'
  | 'Resume'
  | 'Resolve'
  | 'Reopen'
  | 'ChangePriority'
  | 'AddInternalNote'
  | 'Assign'
  | 'Approve'
  | 'Reject'
  | 'Comment'
  | 'Attach'
  | 'Rate'
  | 'AskReassign'
  | 'WithdrawReassignAsk'
  | 'DeclineReassignAsk';
export type FieldRule = 'Hidden' | 'Optional' | 'Required';
export type DeviceType = 'Laptop' | 'Desktop' | 'Monitor' | 'Printer' | 'Mobile' | 'Other';

export const HOLD_REASON_LABEL: Record<HoldReason, string> = {
  Information: 'Waiting for information from the requester',
  ThirdParty: 'Waiting for a third party',
  Approval: 'Waiting for an Admin to approve',
};

export type ApprovalDecision = 'Pending' | 'Approved' | 'Rejected';
export type ApproverType = 'ReportingManager' | 'AdminFallback' | 'Admin';

export const DEVICE_TYPES: DeviceType[] = [
  'Laptop',
  'Desktop',
  'Monitor',
  'Printer',
  'Mobile',
  'Other',
];

export interface CategoryInfo {
  name: string;
  description: string;
}

/** The answer to "Check my reason". Available is false when the AI could not answer; then nothing is shown. */
export interface ReasonCheck {
  available: boolean;
  isClear: boolean | null;
  tip: string | null;
  /** Always "AI suggestion": the result is advice, never a decision. */
  label: string;
}

/** A sub-category as a list filter offers it; deactivated ones are included. */
export interface SubCategoryFilterOption {
  id: number;
  name: string;
  isActive: boolean;
}

export interface SubCategory {
  id: number;
  name: string;
  description: string;
  defaultPriority: Priority;
  minimumPriority: Priority;
  slaTargetMinutes: number;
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
  /** VPN Access only. The date is yyyy-mm-dd. */
  vpnStartDate?: string | null;
  vpnDurationMonths?: number | null;
  vpnReason?: string | null;
  /** The assistant chat that drafted this request, so the use of the assistant can be counted. */
  assistantInteractionId?: number | null;
}

export interface RequestListItem {
  id: number;
  reference: string;
  title: string;
  subCategory: string;
  priority: Priority;
  status: RequestStatus;
  holdReason: HoldReason | null;
  assetTag: string | null;
  assigneeName: string | null;
  createdAt: string;
  /** Support asked a question on hold and the person has not answered it yet. */
  needsReply: boolean;
}

/** The SLA clock. Remaining is negative once the target has passed. DueAt is null while paused or stopped. */
export interface Sla {
  state: SlaState;
  dueAt: string | null;
  targetMinutes: number;
  usedMinutes: number;
  remainingMinutes: number;
}

/** An Assignee an Admin can give the request to. */
export interface AssigneeOption {
  id: number;
  fullName: string;
  openRequests: number;
  isAvailable: boolean;
  isCurrent: boolean;
}

export interface PriorityOption {
  priority: Priority;
  slaTargetMinutes: number;
}

/** The approval asked for a request: the pending one, or else the latest one that was decided. */
export interface ApprovalInfo {
  id: number;
  kind: 'SubCategoryApproval' | 'AssigneeHold';
  approverName: string;
  approverType: ApproverType;
  requestedAt: string;
  decision: ApprovalDecision;
  decidedByName: string | null;
  decidedAt: string | null;
  decisionReason: string | null;
  /** Plain text. Shown only with an "AI-generated" label. */
  aiSummary: string | null;
  /** For an Assignee's hold: who asked. Empty when the sub-category asked for the approval. */
  requestedByName: string | null;
  /** What the person who asked wrote to the approver. */
  requestNote: string | null;
}

/** An Assignee's question to the Admins, not decided yet: give this request to someone else. */
export interface ReassignAsk {
  askedByName: string;
  reason: string;
  askedAt: string;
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
  holdReason: HoldReason | null;
  requesterName: string;
  assigneeName: string | null;
  assetTag: string | null;
  deviceType: DeviceType | null;
  targetSystem: string | null;
  vpnStartDate: string | null;
  vpnDurationMonths: number | null;
  vpnReason: string | null;
  /** Set when the VPN request is resolved: start date plus the months, minus one day. */
  vpnExpiryDate: string | null;
  approval: ApprovalInfo | null;
  slaTargetMinutes: number;
  createdAt: string;
  updatedAt: string;
  resolvedAt: string | null;
  minimumPriority: Priority;
  reopenCount: number;
  sla: Sla;
  /** What the signed-in user may do now. The screen offers only these. */
  actions: RequestAction[];
  /** The priorities this request can be changed to, with the SLA target of each. Empty unless the viewer may change it. */
  priorityOptions: PriorityOption[];
  /** The active Assignees, for an Admin who may assign. Empty for everybody else. */
  assigneeOptions: AssigneeOption[];
  /** How the Requester rated the resolution. Seen by the Requester and by support, never by an approver. */
  rating: RequestRating | null;
  /** Sent back with a change so a request edited by someone else in between is refused. */
  rowVersion: string;
  /** On hold for information, and the requester has answered. */
  requesterReplied: boolean;
  /** Sent to support staff only. Null when nobody asks. */
  reassignAsk: ReassignAsk | null;
}

export interface RequestRating {
  score: number;
  comment: string | null;
  ratedAt: string;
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

export type RequestSortField = 'Created' | 'Reference' | 'Priority' | 'Status' | 'Urgency';

/** The filters, sort and paging of a request list. Empty values mean "no filter". */
export interface RequestListFilters {
  page: number;
  pageSize: number;
  status: RequestStatus | '';
  priority: Priority | '';
  subCategoryId: number | null;
  search: string;
  createdFrom: string;
  createdTo: string;
  sort: RequestSortField;
  descending: boolean;
}

export const DEFAULT_LIST_FILTERS: RequestListFilters = {
  page: 1,
  pageSize: 10,
  status: '',
  priority: '',
  subCategoryId: null,
  search: '',
  createdFrom: '',
  createdTo: '',
  sort: 'Created',
  descending: true,
};

export interface AssignedRequestItem {
  id: number;
  reference: string;
  title: string;
  subCategory: string;
  requesterName: string;
  priority: Priority;
  status: RequestStatus;
  holdReason: HoldReason | null;
  sla: Sla;
  createdAt: string;
  /** On hold for information, and the requester has answered: the work can go on. */
  requesterReplied: boolean;
}

export type AssignedQuickView = 'Open' | 'All' | 'RequesterReplied' | 'AtRisk' | 'Overdue';

/** The shared list filters plus the quick view of the queue. A chosen status replaces the Open view. */
export interface AssignedRequestsFilters extends RequestListFilters {
  view: AssignedQuickView;
}

export type AdminQuickView =
  | 'All'
  | 'Open'
  | 'Unassigned'
  | 'WaitingForApproval'
  | 'ApprovalWaitingTooLong'
  | 'AtRisk'
  | 'Overdue'
  | 'Reopened'
  | 'ReassignAsked'
  | 'RequesterReplied';

/** The shared list filters plus the ones only an Admin has. */
export interface AllRequestsFilters extends RequestListFilters {
  view: AdminQuickView;
  assigneeId: number | null;
}

/** The shared list filters plus: only the requests not resolved yet, and only those that wait for the person's reply. */
export interface MyRequestsFilters extends RequestListFilters {
  open: boolean;
  needsReply: boolean;
}

export const DEFAULT_MY_FILTERS: MyRequestsFilters = {
  ...DEFAULT_LIST_FILTERS,
  open: false,
  needsReply: false,
};

/** The queue is most urgent first: priority, then answered requests, then the nearest SLA due time (US-6.2). */
export const DEFAULT_ASSIGNED_FILTERS: AssignedRequestsFilters = {
  ...DEFAULT_LIST_FILTERS,
  sort: 'Urgency',
  descending: false,
  view: 'Open',
};

export const DEFAULT_ALL_FILTERS: AllRequestsFilters = {
  ...DEFAULT_LIST_FILTERS,
  view: 'All',
  assigneeId: null,
};

export interface AllRequestItem {
  id: number;
  reference: string;
  title: string;
  subCategory: string;
  requesterName: string;
  priority: Priority;
  status: RequestStatus;
  holdReason: HoldReason | null;
  assigneeId: number | null;
  assigneeName: string | null;
  isOverdue: boolean;
  createdAt: string;
  /** Its Assignee asks for it to be given to someone else. */
  reassignAsked: boolean;
  /** On hold for information, and the Requester has answered. */
  requesterReplied: boolean;
}

export interface AllRequestsSummary {
  all: number;
  open: number;
  unassigned: number;
  waitingForApproval: number;
  approvalWaitingTooLong: number;
  atRisk: number;
  overdue: number;
  reopened: number;
  resolved: number;
  reassignAsked: number;
  requesterReplied: number;
}

export interface AssignedSummary {
  open: number;
  /** Close to the deadline. The overdue ones are counted apart. */
  atRisk: number;
  onHold: number;
  resolvedThisWeek: number;
  overdue: number;
  requesterReplied: number;
  /** The counts on the quick views. Resolved is of all time, as the Resolved view lists. */
  total: number;
  new: number;
  inProgress: number;
  resolved: number;
  /** Whether new requests come to this Assignee, and the names of the active sub-categories they handle. An Admin sets both. */
  isAvailable: boolean;
  subCategories: string[];
}

export interface ChangeStatusPayload {
  toStatus: RequestStatus;
  holdReason?: HoldReason;
  comment?: string;
  rowVersion: string;
}

export interface ChangePriorityPayload {
  priority: Priority;
  reason: string;
  rowVersion: string;
  /** Sent only when the priority is the one a suggestion recommended, so its use is counted. */
  suggestionInteractionId?: number;
}

export type CommentRole = 'Requester' | 'Assignee' | 'Admin';

/** A reply someone typed, or the words that went with a hold, a resolution or a rejection. */
export type CommentKind = 'Reply' | 'OnHold' | 'Resolution' | 'Rejection' | 'Approval' | 'Reopening';

export interface RequestComment {
  id: number;
  authorId: number;
  authorName: string;
  authorRole: CommentRole;
  body: string;
  isInternal: boolean;
  createdAt: string;
  kind: CommentKind;
  /** Why the request was put on hold. Set only when the kind is OnHold. */
  holdReason: HoldReason | null;
}

export interface MyRequestsSummary {
  active: number;
  waitingForResponse: number;
  resolvedLast30Days: number;
  /** Requests that wait for the person's answer. */
  needsReply: number;
  /** The counts on the quick views. Resolved is of all time, as the Resolved view lists. */
  total: number;
  new: number;
  inProgress: number;
  resolved: number;
}

export type ApprovalKind = 'SubCategoryApproval' | 'AssigneeHold';

/** A request waiting for the signed-in user's decision, with what they need to decide. */
export interface PendingApproval {
  approvalId: number;
  requestId: number;
  reference: string;
  title: string;
  subCategory: string;
  requesterName: string;
  kind: ApprovalKind;
  approverType: ApproverType;
  requestedAt: string;
  /** For an Assignee's hold: who asked. */
  requestedByAssigneeName: string | null;
  /** For an Assignee's hold: what they wrote to the approver. */
  requestNote: string | null;
  /** What the requester wrote: the VPN reason, or else the description. */
  justification: string;
  targetSystem: string | null;
  vpnStartDate: string | null;
  vpnDurationMonths: number | null;
  vpnEndDate: string | null;
  /** Plain text, shown with an "AI-generated" label. */
  aiSummary: string | null;
  rowVersion: string;
  /** Waited longer than the reminder time (2 working days) without a decision. */
  isOverdue: boolean;
}

export interface ApprovalSummary {
  canApprove: boolean;
  pendingCount: number;
  reminderAfterWorkingDays: number;
}

/** A file on a request. The stored name stays on the server. */
export interface Attachment {
  id: number;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  uploadedByName: string;
  createdAt: string;
  /** The server's answer to "may the signed-in person remove this file?", so the screen never repeats the rule. */
  canRemove: boolean;
}
