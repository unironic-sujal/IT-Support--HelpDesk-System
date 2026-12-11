import { convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { DEFAULT_LIST_FILTERS } from '../core/api/requests.models';
import { filtersFromParams, hasActiveFilters, paramsFromFilters } from './list-query-params';

describe('list query params', () => {
  it('uses the defaults for an empty URL', () => {
    expect(filtersFromParams(convertToParamMap({}))).toEqual(DEFAULT_LIST_FILTERS);
  });

  it('reads every supported filter', () => {
    const filters = filtersFromParams(
      convertToParamMap({
        page: '2',
        pageSize: '25',
        status: 'InProgress',
        priority: 'High',
        subCategoryId: '3',
        search: 'dock',
        createdFrom: '2026-12-01',
        createdTo: '2026-12-09',
        sort: 'Priority',
        descending: 'false',
      }),
    );

    expect(filters).toEqual({
      page: 2,
      pageSize: 25,
      status: 'InProgress',
      priority: 'High',
      subCategoryId: 3,
      search: 'dock',
      createdFrom: '2026-12-01',
      createdTo: '2026-12-09',
      sort: 'Priority',
      descending: false,
    });
  });

  it('ignores values it does not know instead of breaking the page', () => {
    const filters = filtersFromParams(
      convertToParamMap({ page: '-4', pageSize: '7', status: 'Bogus', priority: 'x', subCategoryId: 'abc', createdFrom: 'tomorrow', sort: 'Title' }),
    );

    expect(filters).toEqual(DEFAULT_LIST_FILTERS);
  });

  it('puts only non-default values into the URL', () => {
    expect(paramsFromFilters(DEFAULT_LIST_FILTERS)).toEqual({
      page: null,
      pageSize: null,
      status: null,
      priority: null,
      subCategoryId: null,
      search: null,
      createdFrom: null,
      createdTo: null,
      sort: null,
      descending: null,
    });
    expect(paramsFromFilters({ ...DEFAULT_LIST_FILTERS, status: 'Resolved', page: 3 })).toMatchObject({ status: 'Resolved', page: 3 });
  });

  it('knows when a filter is active', () => {
    expect(hasActiveFilters(DEFAULT_LIST_FILTERS)).toBe(false);
    expect(hasActiveFilters({ ...DEFAULT_LIST_FILTERS, search: '  ' })).toBe(false);
    expect(hasActiveFilters({ ...DEFAULT_LIST_FILTERS, priority: 'Low' })).toBe(true);
  });
});

describe('list defaults of a page', () => {
  const urgent = { ...DEFAULT_LIST_FILTERS, sort: 'Urgency' as const, descending: false };

  it('reads the page defaults when the URL has no sort', () => {
    const filters = filtersFromParams(convertToParamMap({}), urgent);

    expect(filters.sort).toBe('Urgency');
    expect(filters.descending).toBe(false);
  });

  it('keeps the sort out of the URL while it is the page default', () => {
    expect(paramsFromFilters(urgent, urgent)['sort']).toBeNull();
    expect(paramsFromFilters({ ...urgent, sort: 'Created', descending: true }, urgent)['sort']).toBe('Created');
  });
});
