import { convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { DEFAULT_MY_FILTERS } from '../core/api/requests.models';
import { hasActiveMyFilters, myFiltersFromParams, myParamsFromFilters } from './my-query-params';

describe('My Requests query parameters', () => {
  it('reads the reply filter and the shared filters from the URL', () => {
    const filters = myFiltersFromParams(
      convertToParamMap({ needsReply: 'true', open: 'true', priority: 'High', search: 'vpn' }),
    );

    expect(filters).toMatchObject({
      needsReply: true,
      open: true,
      priority: 'High',
      search: 'vpn',
      sort: 'Created',
      descending: true,
    });
  });

  it('shows every request unless the URL says true', () => {
    expect(myFiltersFromParams(convertToParamMap({}))).toEqual(DEFAULT_MY_FILTERS);
    expect(myFiltersFromParams(convertToParamMap({ needsReply: 'yes' })).needsReply).toBe(false);
    expect(myFiltersFromParams(convertToParamMap({ open: 'yes' })).open).toBe(false);
  });

  it('writes only what differs from the defaults', () => {
    expect(myParamsFromFilters(DEFAULT_MY_FILTERS)).toMatchObject({
      open: null,
      needsReply: null,
      status: null,
    });
    expect(myParamsFromFilters({ ...DEFAULT_MY_FILTERS, needsReply: true })).toMatchObject({
      needsReply: true,
    });
    expect(myParamsFromFilters({ ...DEFAULT_MY_FILTERS, open: true })).toMatchObject({
      open: true,
    });
  });

  it('counts the open and reply filters as active filters', () => {
    expect(hasActiveMyFilters(DEFAULT_MY_FILTERS)).toBe(false);
    expect(hasActiveMyFilters({ ...DEFAULT_MY_FILTERS, open: true })).toBe(true);
    expect(hasActiveMyFilters({ ...DEFAULT_MY_FILTERS, needsReply: true })).toBe(true);
    expect(hasActiveMyFilters({ ...DEFAULT_MY_FILTERS, search: 'x' })).toBe(true);
  });
});
