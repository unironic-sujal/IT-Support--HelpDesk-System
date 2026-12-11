export type Role = 'Requester' | 'Assignee' | 'Admin';

export interface AuthUser {
  id: number;
  email: string;
  fullName: string;
  role: Role;
  department?: string | null;
}

export interface LoginPayload {
  email: string;
  password: string;
}

export interface LoginResponse {
  accessToken: string;
  expiresAtUtc: string;
  user: AuthUser;
}