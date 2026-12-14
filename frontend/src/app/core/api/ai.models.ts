import { DeviceType } from './requests.models';

/** Which AI features are switched on. A feature that is off is not offered on screen. */
export interface AiFeatures {
  intake: boolean;
  assigneeSuggestion: boolean;
}

export type IntakeRole = 'user' | 'assistant';

export interface IntakeMessage {
  role: IntakeRole;
  text: string;
}

/** The request as the assistant has put it together so far. A value that did not pass the checks is null. */
export interface IntakeDraft {
  subCategoryId: number | null;
  subCategoryName: string | null;
  title: string | null;
  description: string | null;
  assetTag: string | null;
  deviceType: DeviceType | null;
  targetSystem: string | null;
  /** yyyy-mm-dd */
  vpnStartDate: string | null;
  vpnDurationMonths: number | null;
  vpnReason: string | null;
}

/** A detail the request still needs. Field is the name of the form control. */
export interface IntakeMissing {
  field: string;
  label: string;
}

export interface IntakeAnswer {
  reply: string;
  /** True when the form will accept the draft as it is. */
  ready: boolean;
  missing: IntakeMissing[];
  draft: IntakeDraft;
  source: 'ai' | 'basic';
  /** "AI suggestion" or "Basic assistant": the draft is advice, never a decision. */
  label: string;
  interactionId: number | null;
}

/**
 * One Assignee as the suggestion ranks them. Rank 1 fits best. Only the one marked as the pick can be suggested. The reason is made
 * from the numbers and is given for the first few candidates. The rating is null until there are enough ratings to mean something.
 */
export interface AssigneeSuggestion {
  assigneeId: number;
  fullName: string;
  rank: number;
  isRecommended: boolean;
  isCurrent: boolean;
  isAvailable: boolean;
  linkedToSubCategory: boolean;
  openRequests: number;
  overdueRequests: number;
  resolvedSimilar: number;
  ratingCount: number;
  averageRating: number | null;
  reason: string | null;
}

export interface AssigneeSuggestions {
  candidates: AssigneeSuggestion[];
  recommendedAssigneeId: number | null;
  source: 'ai' | 'basic';
  /** "AI suggestion" or "Basic suggestion": the pick is advice, the Admin decides. */
  label: string;
  /** Sent back when the Admin assigns the pick, so its use can be counted. */
  interactionId: number | null;
  windowDays: number;
  /** Why there is no pick, when there is none. */
  note: string | null;
}
