/** The sign-in history: every attempt to sign in, and how it ended. */

export type SignInOutcome =
  | 'SignedIn'
  | 'WrongPassword'
  | 'AccountLocked'
  | 'RefusedWhileLocked'
  | 'UnknownAccount'
  | 'InactiveAccount';

export interface SignInEvent {
  id: number;
  outcome: SignInOutcome;
  /** Empty when no account has the address. */
  userName: string | null;
  /** The address as it was typed. */
  email: string;
  ipAddress: string | null;
  device: string;
  createdAt: string;
}

export interface SignInFilters {
  page: number;
  pageSize: number;
  /** `Failed` for every refused sign-in, one outcome, or empty for all. */
  result: string;
  /** A day, yyyy-MM-dd, or empty. */
  from: string;
  to: string;
  search: string;
}

export const DEFAULT_SIGN_IN_FILTERS: SignInFilters = {
  page: 1,
  pageSize: 25,
  result: '',
  from: '',
  to: '',
  search: '',
};

export const SIGN_IN_OUTCOME_LABELS: Record<SignInOutcome, string> = {
  SignedIn: 'Signed in',
  WrongPassword: 'Wrong password',
  AccountLocked: 'Wrong password, now locked',
  RefusedWhileLocked: 'Account was locked',
  UnknownAccount: 'No such account',
  InactiveAccount: 'Inactive account',
};

/** What the result filter offers. */
export const SIGN_IN_RESULTS: { code: string; label: string }[] = [
  { code: 'SignedIn', label: SIGN_IN_OUTCOME_LABELS.SignedIn },
  { code: 'Failed', label: 'All failed sign-ins' },
  ...(Object.entries(SIGN_IN_OUTCOME_LABELS) as [SignInOutcome, string][])
    .filter(([code]) => code !== 'SignedIn')
    .map(([code, label]) => ({ code, label })),
];

export function hasSignInFilters(filters: SignInFilters): boolean {
  return (
    filters.result !== '' ||
    filters.from !== '' ||
    filters.to !== '' ||
    filters.search.trim() !== ''
  );
}
