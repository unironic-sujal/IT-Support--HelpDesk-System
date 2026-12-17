import { describe, expect, it } from 'vitest';
import { safeReturnUrl } from './return-url';

describe('safeReturnUrl', () => {
  it('accepts a page of this app, with its query', () => {
    expect(safeReturnUrl('/requests/12')).toBe('/requests/12');
    expect(safeReturnUrl('/assigned?priority=High&page=2')).toBe('/assigned?priority=High&page=2');
  });

  it('refuses anything that could leave the app', () => {
    expect(safeReturnUrl('https://evil.example/x')).toBeNull();
    expect(safeReturnUrl('//evil.example/x')).toBeNull();
    expect(safeReturnUrl('/\\evil.example')).toBeNull();
    expect(safeReturnUrl('javascript:alert(1)')).toBeNull();
  });

  it('ignores an empty value and the login and root pages', () => {
    expect(safeReturnUrl(null)).toBeNull();
    expect(safeReturnUrl('')).toBeNull();
    expect(safeReturnUrl('/')).toBeNull();
    expect(safeReturnUrl('/login')).toBeNull();
    expect(safeReturnUrl('/login?reason=expired')).toBeNull();
    expect(safeReturnUrl('/set-password')).toBeNull();
    expect(safeReturnUrl('/set-password?returnUrl=%2Fassigned')).toBeNull();
  });
});
