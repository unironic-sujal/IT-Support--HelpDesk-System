import { ParamMap } from '@angular/router';
import { DEFAULT_MY_FILTERS, MyRequestsFilters } from '../core/api/requests.models';
import { filtersFromParams, hasActiveFilters, paramsFromFilters } from './list-query-params';

/** The URL of My Requests: the shared filters, whether only open requests are shown, and whether only those that wait for the person's reply are. */
export function myFiltersFromParams(params: ParamMap): MyRequestsFilters {
  return {
    ...filtersFromParams(params),
    open: params.get('open') === 'true',
    needsReply: params.get('needsReply') === 'true',
  };
}

export function myParamsFromFilters(
  filters: MyRequestsFilters,
): Record<string, string | number | boolean | null> {
  return {
    ...paramsFromFilters(filters),
    open: filters.open ? true : null,
    needsReply: filters.needsReply ? true : null,
  };
}

/** True when anything narrows the list, including the reply filter. */
export function hasActiveMyFilters(filters: MyRequestsFilters): boolean {
  return (
    hasActiveFilters(filters) ||
    filters.open !== DEFAULT_MY_FILTERS.open ||
    filters.needsReply !== DEFAULT_MY_FILTERS.needsReply
  );
}
