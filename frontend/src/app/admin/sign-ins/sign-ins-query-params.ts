import { ParamMap } from '@angular/router';
import {
  DEFAULT_SIGN_IN_FILTERS,
  SIGN_IN_RESULTS,
  SignInFilters,
} from '../../core/api/sign-ins.models';

const DATE = /^\d{4}-\d{2}-\d{2}$/;

/**
 * Reads the filters of the sign-in history from the URL. Anything unknown falls back to "all", so a bad link never breaks the page. The
 * page and its size are not in the URL: a link always starts on the first page.
 */
export function signInFiltersFromParams(
  params: ParamMap,
  current: SignInFilters = DEFAULT_SIGN_IN_FILTERS,
): SignInFilters {
  const result = params.get('result');
  const from = params.get('from');
  const to = params.get('to');

  return {
    page: 1,
    pageSize: current.pageSize,
    result: SIGN_IN_RESULTS.some(({ code }) => code === result) ? (result as string) : '',
    from: from !== null && DATE.test(from) ? from : '',
    to: to !== null && DATE.test(to) ? to : '',
    search: (params.get('search') ?? '').slice(0, 100),
  };
}

/** Only what narrows the history goes into the URL. */
export function signInParamsFromFilters(filters: SignInFilters): Record<string, string | null> {
  return {
    result: filters.result || null,
    from: filters.from || null,
    to: filters.to || null,
    search: filters.search.trim() || null,
  };
}

/** True when two sets of filters show the same lines, whatever page they are on. */
export function sameSignInFilters(a: SignInFilters, b: SignInFilters): boolean {
  return JSON.stringify(signInParamsFromFilters(a)) === JSON.stringify(signInParamsFromFilters(b));
}
