import { DeviceType, Priority, SlaState } from './requests.models';

/** Which AI features are switched on. A feature that is off is not offered on screen. */
export interface AiFeatures {
  intake: boolean;
  assigneeSuggestion: boolean;
  /** The help Assignees and Admins get on a request: for now the suggested priority. */
  workbench: boolean;
  /** The Admin's written digest of the last days. */
  digest: boolean;
  /** The Assignee's assistant: a chat that answers questions about their own queue. */
  assistant: boolean;
  /** The Requester's assistant: a chat that answers questions about their own requests and the help desk. */
  requesterAssistant: boolean;
  /** The Admin's assistant: a chat that can look into everything on the Admin side. It only reads and guides. */
  adminAssistant: boolean;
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
  /** Had this request before and asked for it to go to someone else, so is never the pick. */
  handedBack: boolean;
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

/** A few plain lines on what a conversation says. The lines are advice for the reader, never posted anywhere. */
export interface CatchUpSummary {
  lines: string[];
  /** How many messages the summary is based on. */
  messageCount: number;
  source: 'ai' | 'basic';
  /** "AI summary" or "Basic summary". */
  label: string;
  interactionId: number | null;
}

/** A draft of a public reply, greeting and sign-off included. It is put in the reply box and the person edits it before posting. */
export interface ReplyDraft {
  text: string;
  source: 'ai' | 'basic';
  /** "AI draft" or "Basic draft". */
  label: string;
  /** Sent back when the draft is posted, so its use can be counted. */
  interactionId: number | null;
}

/** The periods a digest can cover, in days. */
export type DigestDays = 7 | 30;

/** One of the numbers a digest was written from, as the Admin sees it under "Show the numbers". */
export interface DigestNumber {
  label: string;
  value: string;
}

/**
 * A short written reading of the last days for the Admin. Highlights, watch and themes may be empty. The numbers are the figures it
 * was made from. Nothing in it names a person.
 */
export interface Digest {
  days: number;
  generatedAt: string;
  headline: string;
  highlights: string[];
  watch: string[];
  themes: string[];
  numbers: DigestNumber[];
  source: 'ai' | 'basic';
  /** "AI digest" or "Basic digest". */
  label: string;
  interactionId: number;
}

/**
 * The priority the help desk's rules recommend for a request, with the reasons. The recommended priority is null when nothing in the
 * request suggests a change; then the note says so. The reasons are plain sentences made by the help desk, never text of a model.
 */
export interface PrioritySuggestion {
  current: Priority;
  recommended: Priority | null;
  reasons: string[];
  source: 'ai' | 'basic' | null;
  /** "AI suggestion" or "Basic suggestion": the priority is advice, the person decides. */
  label: string | null;
  /** Sent back when the recommended priority is applied, so its use can be counted. */
  interactionId: number | null;
  note: string | null;
}

/** One message of the assistant chat. `fromUser` is true for what the Assignee wrote. */
export interface AssistantMessage {
  fromUser: boolean;
  text: string;
}

/** A request an answer is about, as the help desk has it, so a card can show it and open it. `status` and `dueText` are words. */
export interface AssistantRequestCard {
  id: number;
  reference: string;
  title: string;
  status: string;
  priority: Priority;
  sla: SlaState;
  dueText: string;
}

/**
 * The assistant's answer: plain text and the requests it is about. `source` says whether a model or the basic rules wrote it and
 * `label` says so in words. `onTopic` is false when the question was not about the help desk.
 */
export interface AssistantAnswer {
  text: string;
  requests: AssistantRequestCard[];
  source: 'ai' | 'basic';
  label: string;
  onTopic: boolean;
  /** Only for a Requester: the person wants something new, so the answer gets a button to the New request page. */
  suggestNewRequest?: boolean;
  /** Only for an Admin: the screens worth opening for this answer. */
  links?: AdminLink[];
  /** Only for an Admin: what was looked at to write the answer. Empty for a basic answer. */
  checked?: string[];
}

/**
 * A screen the Admin's assistant sends the Admin to, ready for the router. The server built the path and the filters from a fixed list of
 * screens and values, so the browser only follows it.
 */
export interface AdminLink {
  label: string;
  path: string;
  query: Record<string, string>;
}

export type AttentionSeverity = 'high' | 'medium' | 'info';

/** One thing the help desk's own rules found that needs the Admin's attention. It is made by rules, never by a model. */
export interface AdminAttentionItem {
  severity: AttentionSeverity;
  text: string;
  link: AdminLink | null;
}
