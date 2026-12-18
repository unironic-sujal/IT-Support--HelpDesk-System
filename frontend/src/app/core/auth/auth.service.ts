import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, map, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthUser, ChangePasswordPayload, LoginPayload, LoginResponse, Role } from './auth.models';
import { safeReturnUrl } from './return-url';

export const SESSION_STORAGE_KEY = 'helpdesk.session';

const LANDING_PATHS: Record<Role, string> = {
  Requester: '/my-requests',
  Assignee: '/assigned',
  Admin: '/dashboard',
};

interface Session {
  accessToken: string;
  expiresAtUtc: string;
  user: AuthUser;
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly session = signal<Session | null>(this.restore());

  readonly user = computed(() => this.session()?.user ?? null);
  readonly isAuthenticated = computed(() => this.session() !== null);
  /** True while the password is one an Admin chose, so the person has to choose their own first. */
  readonly mustChangePassword = computed(() => this.session()?.user.mustChangePassword === true);

  get token(): string | null {
    return this.session()?.accessToken ?? null;
  }

  login(payload: LoginPayload): Observable<AuthUser> {
    return this.http.post<LoginResponse>(`${environment.apiBaseUrl}/api/auth/login`, payload).pipe(
      tap((response) =>
        this.store({ accessToken: response.accessToken, expiresAtUtc: response.expiresAtUtc, user: response.user }),
      ),
      map((response) => response.user),
    );
  }

  /** Chooses a new password. The answer carries a fresh token, because the one that asked is ended by the change. */
  changePassword(payload: ChangePasswordPayload): Observable<AuthUser> {
    return this.http.post<LoginResponse>(`${environment.apiBaseUrl}/api/auth/change-password`, payload).pipe(
      tap((response) =>
        this.store({ accessToken: response.accessToken, expiresAtUtc: response.expiresAtUtc, user: response.user }),
      ),
      map((response) => response.user),
    );
  }

  /** Asks for an emailed link to choose a new password. The API answers the same whether or not the address has an account. */
  requestPasswordReset(email: string): Observable<void> {
    return this.http.post<void>(`${environment.apiBaseUrl}/api/auth/forgot-password`, { email });
  }

  /** Chooses a new password with the token of an emailed link. It ends the account's sessions and does not sign anyone in. */
  resetPassword(token: string, newPassword: string): Observable<void> {
    return this.http.post<void>(`${environment.apiBaseUrl}/api/auth/reset-password`, { token, newPassword });
  }

  /**
   * The API said this account has to choose a password (for example from a tab that was open before an Admin set a new one):
   * remember it and go to the screen for it.
   */
  requirePasswordChange(): void {
    const session = this.session();
    if (!session) {
      return;
    }

    this.store({ ...session, user: { ...session.user, mustChangePassword: true } });
    void this.router.navigate(['/set-password']);
  }

  /**
   * Removes the session and goes to the login page. Pass 'expired' to show the session-expired message there.
   * A deliberate sign-out also tells the server, so the token stops working even before it would have expired.
   */
  logout(reason?: 'expired'): void {
    const token = this.token;
    if (token && !reason) {
      // Best effort: the person is signed out here whether or not the server answers.
      this.http
        .post(`${environment.apiBaseUrl}/api/auth/logout`, null, { headers: { Authorization: `Bearer ${token}` } })
        .subscribe({ error: () => undefined });
    }

    sessionStorage.removeItem(SESSION_STORAGE_KEY);
    this.session.set(null);
    // An expired session comes back to the page it was on after the next sign in.
    const returnUrl = reason ? safeReturnUrl(this.router.url) : null;
    void this.router.navigate(['/login'], { queryParams: { ...(reason ? { reason } : {}), ...(returnUrl ? { returnUrl } : {}) } });
  }

  landingPath(role: Role): string {
    return LANDING_PATHS[role];
  }

  private store(session: Session): void {
    sessionStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify(session));
    this.session.set(session);
  }

  private restore(): Session | null {
    try {
      const raw = sessionStorage.getItem(SESSION_STORAGE_KEY);
      if (!raw) {
        return null;
      }

      const session = JSON.parse(raw) as Session;
      if (new Date(session.expiresAtUtc).getTime() <= Date.now()) {
        sessionStorage.removeItem(SESSION_STORAGE_KEY);
        return null;
      }

      return session;
    } catch {
      sessionStorage.removeItem(SESSION_STORAGE_KEY);
      return null;
    }
  }
}