import { ParamMap } from '@angular/router';
import {
  DEFAULT_LIST_FILTERS,
  Priority,
  RequestListFilters,
  RequestSortField,
  RequestStatus,
} from '../core/api/requests.models';

const STATUSES: RequestStatus[] = ['New', 'InProgress', 'BlockedWaitingForApproval', 'Resolved'];
const PRIORITIES: Priority[] = ['Critical', 'High', 'Medium', 'Low'];
const SORTS: RequestSortField[] = ['Created', 'Reference', 'Priority', 'Status', 'Urgency'];
const PAGE_SIZES = [10, 25, 50];

/** Reads list filters from the URL. Anything unknown falls back to the default, so a bad link never breaks the page. */
export function filtersFromParams(params: ParamMap, defaults: RequestListFilters = DEFAULT_LIST_FILTERS): RequestListFilters {
  const status = params.get('status');
  const priority = params.get('priority');
  const sort = params.get('sort');
  const pageSize = Number(params.get('pageSize'));
  const page = Number(params.get('page'));
  const subCategoryId = Number(params.get('subCategoryId'));

  return {
    page: Number.isInteger(page) && page >= 1 ? page : DEFAULT_LIST_FILTERS.page,
    pageSize: PAGE_SIZES.includes(pageSize) ? pageSize : DEFAULT_LIST_FILTERS.pageSize,
    status: STATUSES.includes(status as RequestStatus) ? (status as RequestStatus) : '',
    priority: PRIORITIES.includes(priority as Priority) ? (priority as Priority) : '',
    subCategoryId: Number.isInteger(subCategoryId) && subCategoryId > 0 ? subCategoryId : null,
    search: (params.get('search') ?? '').slice(0, 100),
    createdFrom: validDate(params.get('createdFrom')),
    createdTo: validDate(params.get('createdTo')),
    sort: SORTS.includes(sort as RequestSortField) ? (sort as RequestSortField) : defaults.sort,
    descending: params.get('descending') === null ? defaults.descending : params.get('descending') === 'true',
  };
}

/** Only values that differ from the defaults go into the URL. */
export function paramsFromFilters(
  filters: RequestListFilters,
  defaults: RequestListFilters = DEFAULT_LIST_FILTERS,
): Record<string, string | number | boolean | null> {
  const sortChanged = filters.sort !== defaults.sort || filters.descending !== defaults.descending;

  return {
    page: filters.page !== defaults.page ? filters.page : null,
    pageSize: filters.pageSize !== defaults.pageSize ? filters.pageSize : null,
    status: filters.status || null,
    priority: filters.priority || null,
    subCategoryId: filters.subCategoryId,
    search: filters.search.trim() || null,
    createdFrom: filters.createdFrom || null,
    createdTo: filters.createdTo || null,
    sort: sortChanged ? filters.sort : null,
    descending: sortChanged ? filters.descending : null,
  };
}

export function hasActiveFilters(filters: RequestListFilters): boolean {
  return !!(
    filters.status ||
    filters.priority ||
    filters.subCategoryId ||
    filters.search.trim() ||
    filters.createdFrom ||
    filters.createdTo
  );
}

function validDate(value: string | null): string {
  return value && /^\d{4}-\d{2}-\d{2}$/.test(value) ? value : '';
}
