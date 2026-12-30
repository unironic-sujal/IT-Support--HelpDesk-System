import { ParamMap } from '@angular/router';
import { AssignedQuickView, AssignedRequestsFilters, DEFAULT_ASSIGNED_FILTERS } from '../core/api/requests.models';
import { filtersFromParams, hasActiveFilters, paramsFromFilters } from './list-query-params';

const VIEWS: AssignedQuickView[] = ['Open', 'All', 'RequesterReplied', 'AtRisk', 'Overdue'];

/** The URL of the Assignee's queue: the shared filters plus the quick view. */
export function assignedFiltersFromParams(params: ParamMap): AssignedRequestsFilters {
  const view = params.get('view');

  return {
    ...filtersFromParams(params, DEFAULT_ASSIGNED_FILTERS),
    view: VIEWS.includes(view as AssignedQuickView) ? (view as AssignedQuickView) : 'Open',
  };
}

export function assignedParamsFromFilters(filters: AssignedRequestsFilters): Record<string, string | number | boolean | null> {
  return {
    ...paramsFromFilters(filters, DEFAULT_ASSIGNED_FILTERS),
    view: filters.view !== 'Open' ? filters.view : null,
  };
}

/** True when anything narrows the queue, including the quick view. */
export function hasActiveAssignedFilters(filters: AssignedRequestsFilters): boolean {
  return hasActiveFilters(filters) || filters.view !== 'Open';
}
