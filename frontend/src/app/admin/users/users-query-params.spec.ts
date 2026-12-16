import { convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { DEFAULT_USER_FILTERS } from '../../core/api/users.models';
import {
  sameUserFilters,
  userFiltersFromParams,
  userParamsFromFilters,
} from './users-query-params';

describe('Users query parameters', () => {
  it('reads the role, the status and the search from the URL, always starting on the first page', () => {
    const filters = userFiltersFromParams(
      convertToParamMap({ role: 'Assignee', status: 'locked', search: 'omar' }),
      { ...DEFAULT_USER_FILTERS, page: 3, pageSize: 25 },
    );

    expect(filters).toEqual({
      page: 1,
      pageSize: 25,
      role: 'Assignee',
      status: 'locked',
      search: 'omar',
    });
  });

  it('falls back to "all" for values it does not know, so a bad link never breaks the page', () => {
    expect(
      userFiltersFromParams(convertToParamMap({ role: 'Janitor', status: 'sleeping' })),
    ).toEqual(DEFAULT_USER_FILTERS);
  });

  it('keeps a search to 100 characters', () => {
    expect(
      userFiltersFromParams(convertToParamMap({ search: 'x'.repeat(150) })).search,
    ).toHaveLength(100);
  });

  it('writes only what narrows the list', () => {
    expect(userParamsFromFilters(DEFAULT_USER_FILTERS)).toEqual({
      role: null,
      status: null,
      search: null,
    });
    expect(
      userParamsFromFilters({
        ...DEFAULT_USER_FILTERS,
        role: 'Admin',
        status: 'inactive',
        search: ' asha ',
      }),
    ).toEqual({ role: 'Admin', status: 'inactive', search: 'asha' });
  });

  it('sees two sets of filters as the same list whatever page they are on', () => {
    expect(
      sameUserFilters(
        { ...DEFAULT_USER_FILTERS, page: 4, search: 'a ' },
        { ...DEFAULT_USER_FILTERS, search: 'a' },
      ),
    ).toBe(true);
    expect(
      sameUserFilters(DEFAULT_USER_FILTERS, { ...DEFAULT_USER_FILTERS, status: 'locked' }),
    ).toBe(false);
  });
});
