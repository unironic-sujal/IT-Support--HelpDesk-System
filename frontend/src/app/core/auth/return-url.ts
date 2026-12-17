/**
 * The page a visitor wanted before they were sent to sign in (for example the request in an email link).
 * Only an address inside this app is accepted, so a crafted login link cannot send someone to another site.
 */
export function safeReturnUrl(value: string | null | undefined): string | null {
  if (!value || !value.startsWith('/') || value.startsWith('//') || value.includes('\\')) {
    return null;
  }

  const path = value.split(/[?#]/)[0];
  return path === '/' || path === '/login' || path === '/set-password' ? null : value;
}
