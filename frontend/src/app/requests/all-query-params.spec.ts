import { convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { DEFAULT_ALL_FILTERS } from '../core/api/requests.models';
import { allFiltersFromParams, allParamsFromFilters, hasActiveAllFilters } from './all-query-params';

describe('All Requests query parameters', () => {
  it('reads the quick view, the assignee and the shared filters from the URL', () => {
    const filters = allFiltersFromParams(convertToParamMap({ view: 'Overdue', assigneeId: '5', priority: 'High', search: 'dock' }));

    expect(filters).toMatchObject({ view: 'Overdue', assigneeId: 5, priority: 'High', search: 'dock', sort: 'Created', descending: true });
  });

  it('falls back to the defaults for values it does not know', () => {
    expect(allFiltersFromParams(convertToParamMap({ view: 'Everything', assigneeId: 'x' }))).toEqual(DEFAULT_ALL_FILTERS);
  });

  it('writes only what differs from the defaults', () => {
    expect(allParamsFromFilters(DEFAULT_ALL_FILTERS)).toMatchObject({ view: null, assigneeId: null, status: null });
    expect(allParamsFromFilters({ ...DEFAULT_ALL_FILTERS, view: 'Unassigned', assigneeId: 3 })).toMatchObject({ view: 'Unassigned', assigneeId: 3 });
  });

  it('counts the quick view and the assignee as active filters', () => {
    expect(hasActiveAllFilters(DEFAULT_ALL_FILTERS)).toBe(false);
    expect(hasActiveAllFilters({ ...DEFAULT_ALL_FILTERS, view: 'Overdue' })).toBe(true);
    expect(hasActiveAllFilters({ ...DEFAULT_ALL_FILTERS, assigneeId: 2 })).toBe(true);
    expect(hasActiveAllFilters({ ...DEFAULT_ALL_FILTERS, search: 'x' })).toBe(true);
  });
});
