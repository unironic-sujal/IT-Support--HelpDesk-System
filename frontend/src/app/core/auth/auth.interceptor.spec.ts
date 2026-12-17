import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Notifier } from '../ui/notifier';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

describe('authInterceptor', () => {
  const auth = { token: 'jwt-token', logout: vi.fn(), requirePasswordChange: vi.fn() };
  const notifier = { show: vi.fn() };
  let http: HttpClient;
  let controller: HttpTestingController;

  beforeEach(() => {
    auth.logout.mockClear();
    auth.requirePasswordChange.mockClear();
    notifier.show.mockClear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: auth },
        { provide: Notifier, useValue: notifier },
      ],
    });
    http = TestBed.inject(HttpClient);
    controller = TestBed.inject(HttpTestingController);
  });

  it('adds the bearer token to API calls', () => {
    http.get('/api/requests/mine').subscribe();

    const call = controller.expectOne('/api/requests/mine');
    expect(call.request.headers.get('Authorization')).toBe('Bearer jwt-token');
    call.flush({});
  });

  it('does not add the token to the login call or to calls outside the API', () => {
    http.post('/api/auth/login', {}).subscribe();
    http.get('/health').subscribe();

    expect(controller.expectOne('/api/auth/login').request.headers.has('Authorization')).toBe(false);
    expect(controller.expectOne('/health').request.headers.has('Authorization')).toBe(false);
  });

  it('signs the user out and says why on a 401', () => {
    http.get('/api/requests/mine').subscribe({ error: () => undefined });

    controller.expectOne('/api/requests/mine').flush({}, { status: 401, statusText: 'Unauthorized' });

    expect(auth.logout).toHaveBeenCalledWith('expired');
    expect(notifier.show).toHaveBeenCalledWith('Your session expired. Please sign in again.');
  });

  it('keeps the user signed in and shows a message on a 403', () => {
    http.get('/api/requests/mine').subscribe({ error: () => undefined });

    controller.expectOne('/api/requests/mine').flush({}, { status: 403, statusText: 'Forbidden' });

    expect(auth.logout).not.toHaveBeenCalled();
    expect(notifier.show).toHaveBeenCalledWith('You are not allowed to do this.');
  });

  it('sends a person whose account has to choose a password to that screen, without a message', () => {
    http.get('/api/requests/mine').subscribe({ error: () => undefined });

    controller
      .expectOne('/api/requests/mine')
      .flush({ status: 403, code: 'password_change_required' }, { status: 403, statusText: 'Forbidden' });

    expect(auth.requirePasswordChange).toHaveBeenCalled();
    expect(auth.logout).not.toHaveBeenCalled();
    expect(notifier.show).not.toHaveBeenCalled();
  });

  it('leaves a refusal of the password change to the form, such as a locked account', () => {
    http.post('/api/auth/change-password', {}).subscribe({ error: () => undefined });

    controller.expectOne('/api/auth/change-password').flush({ status: 403 }, { status: 403, statusText: 'Forbidden' });

    expect(notifier.show).not.toHaveBeenCalled();
    expect(auth.requirePasswordChange).not.toHaveBeenCalled();
  });

  it('does not treat a refused sign-out as an expired session', () => {
    http.post('/api/auth/logout', null).subscribe({ error: () => undefined });

    const call = controller.expectOne('/api/auth/logout');
    expect(call.request.headers.get('Authorization')).toBe('Bearer jwt-token');
    call.flush({}, { status: 401, statusText: 'Unauthorized' });

    expect(auth.logout).not.toHaveBeenCalled();
    expect(notifier.show).not.toHaveBeenCalled();
  });

  it('does not treat a wrong password on the login call as an expired session', () => {
    http.post('/api/auth/login', {}).subscribe({ error: () => undefined });

    controller.expectOne('/api/auth/login').flush({}, { status: 401, statusText: 'Unauthorized' });

    expect(auth.logout).not.toHaveBeenCalled();
    expect(notifier.show).not.toHaveBeenCalled();
  });
});