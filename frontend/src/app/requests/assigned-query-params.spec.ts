import { convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { DEFAULT_ASSIGNED_FILTERS } from '../core/api/requests.models';
import { assignedFiltersFromParams, assignedParamsFromFilters, hasActiveAssignedFilters } from './assigned-query-params';

describe('Assigned Requests query parameters', () => {
  it('opens on the open requests, most urgent first', () => {
    expect(assignedFiltersFromParams(convertToParamMap({}))).toEqual(DEFAULT_ASSIGNED_FILTERS);
    expect(DEFAULT_ASSIGNED_FILTERS).toMatchObject({ view: 'Open', sort: 'Urgency', descending: false });
  });

  it('reads the quick view and the shared filters, and ignores a view it does not know', () => {
    expect(assignedFiltersFromParams(convertToParamMap({ view: 'Overdue', priority: 'High' }))).toMatchObject({ view: 'Overdue', priority: 'High' });
    expect(assignedFiltersFromParams(convertToParamMap({ view: 'Unassigned' })).view).toBe('Open');
  });

  it('writes the view only when it is not the default', () => {
    expect(assignedParamsFromFilters(DEFAULT_ASSIGNED_FILTERS)).toMatchObject({ view: null, sort: null, status: null });
    expect(assignedParamsFromFilters({ ...DEFAULT_ASSIGNED_FILTERS, view: 'RequesterReplied' })).toMatchObject({ view: 'RequesterReplied' });
  });

  it('counts the view as an active filter', () => {
    expect(hasActiveAssignedFilters(DEFAULT_ASSIGNED_FILTERS)).toBe(false);
    expect(hasActiveAssignedFilters({ ...DEFAULT_ASSIGNED_FILTERS, view: 'AtRisk' })).toBe(true);
    expect(hasActiveAssignedFilters({ ...DEFAULT_ASSIGNED_FILTERS, search: 'dock' })).toBe(true);
  });
});
