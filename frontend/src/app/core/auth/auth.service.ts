import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, map, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthUser, LoginPayload, LoginResponse, Role } from './auth.models';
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

  /** Removes the session and goes to the login page. Pass 'expired' to show the session-expired message there. */
  logout(reason?: 'expired'): void {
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