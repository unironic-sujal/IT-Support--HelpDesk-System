import { ParamMap } from '@angular/router';
import { AdminQuickView, AllRequestsFilters, DEFAULT_ALL_FILTERS } from '../core/api/requests.models';
import { filtersFromParams, hasActiveFilters, paramsFromFilters } from './list-query-params';

const VIEWS: AdminQuickView[] = ['All', 'Open', 'Unassigned', 'WaitingForApproval', 'ApprovalWaitingTooLong', 'AtRisk', 'Overdue', 'Reopened', 'ReassignAsked', 'RequesterReplied'];

/** The URL of the Admin's All Requests list: the shared filters plus the quick view and the assignee. */
export function allFiltersFromParams(params: ParamMap): AllRequestsFilters {
  const view = params.get('view');
  const assigneeId = Number(params.get('assigneeId'));

  return {
    ...filtersFromParams(params, DEFAULT_ALL_FILTERS),
    view: VIEWS.includes(view as AdminQuickView) ? (view as AdminQuickView) : 'All',
    assigneeId: Number.isInteger(assigneeId) && assigneeId > 0 ? assigneeId : null,
  };
}

export function allParamsFromFilters(filters: AllRequestsFilters): Record<string, string | number | boolean | null> {
  return {
    ...paramsFromFilters(filters, DEFAULT_ALL_FILTERS),
    view: filters.view !== 'All' ? filters.view : null,
    assigneeId: filters.assigneeId,
  };
}

/** True when anything narrows the list, including the quick view and the assignee. */
export function hasActiveAllFilters(filters: AllRequestsFilters): boolean {
  return hasActiveFilters(filters) || filters.view !== 'All' || filters.assigneeId !== null;
}
