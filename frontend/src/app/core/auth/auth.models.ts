export type Role = 'Requester' | 'Assignee' | 'Admin';

export interface AuthUser {
  id: number;
  email: string;
  fullName: string;
  role: Role;
  department?: string | null;
  /** True while the password is one an Admin chose: the person has to choose their own before anything else. */
  mustChangePassword?: boolean;
}

export interface LoginPayload {
  email: string;
  password: string;
}

export interface ChangePasswordPayload {
  currentPassword: string;
  newPassword: string;
}

export interface LoginResponse {
  accessToken: string;
  expiresAtUtc: string;
  user: AuthUser;
}