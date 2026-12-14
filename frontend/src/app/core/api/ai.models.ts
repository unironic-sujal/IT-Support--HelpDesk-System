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
