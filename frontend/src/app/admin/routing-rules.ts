import { Routing, RoutingAssignee } from '../core/api/routing.models';

export type AvailabilityFilter = 'all' | 'available' | 'unavailable' | 'inactive';
export type RoutingSort = 'name' | 'busiest' | 'freest';

export interface RoutingFilters {
  search: string;
  availability: AvailabilityFilter;
  subCategoryId: number | null;
  sort: RoutingSort;
}

export const DEFAULT_ROUTING_FILTERS: RoutingFilters = {
  search: '',
  availability: 'all',
  subCategoryId: null,
  sort: 'name',
};

/** Gets automatic assignments: an active account that is marked available. */
export function takesRequests(assignee: RoutingAssignee): boolean {
  return assignee.isActive && assignee.isAvailable;
}

/** How many people can take a new request of this sub-category right now, with one person left out if asked. */
export function coverage(
  assignees: RoutingAssignee[],
  subCategoryId: number,
  exceptId?: number,
): number {
  return assignees.filter(
    (item) =>
      item.id !== exceptId && takesRequests(item) && item.subCategoryIds.includes(subCategoryId),
  ).length;
}

/** The sub-categories that had somebody and have nobody after a change to one person. */
export function newGaps(routing: Routing, changed: RoutingAssignee): string[] {
  const before = routing.assignees;
  const after = before.map((item) => (item.id === changed.id ? changed : item));
  return routing.subCategories
    .filter((item) => coverage(before, item.id) > 0 && coverage(after, item.id) === 0)
    .map((item) => item.name);
}

export function inAvailability(assignee: RoutingAssignee, filter: AvailabilityFilter): boolean {
  switch (filter) {
    case 'available':
      return takesRequests(assignee);
    case 'unavailable':
      return assignee.isActive && !assignee.isAvailable;
    case 'inactive':
      return !assignee.isActive;
    default:
      return true;
  }
}

export function filterAssignees(
  assignees: RoutingAssignee[],
  filters: RoutingFilters,
): RoutingAssignee[] {
  const words = filters.search.trim().toLowerCase();
  const { subCategoryId, sort } = filters;
  const byName = (a: RoutingAssignee, b: RoutingAssignee) => a.fullName.localeCompare(b.fullName);

  return assignees
    .filter(
      (item) =>
        inAvailability(item, filters.availability) &&
        (subCategoryId === null || item.subCategoryIds.includes(subCategoryId)) &&
        (words === '' ||
          item.fullName.toLowerCase().includes(words) ||
          item.email.toLowerCase().includes(words)),
    )
    .sort(
      (a, b) =>
        (sort === 'name'
          ? 0
          : sort === 'busiest'
            ? b.openRequests - a.openRequests
            : a.openRequests - b.openRequests) || byName(a, b),
    );
}

/** "Hardware", "Hardware and VPN Access", "Hardware, VPN Access and Email". */
export function listOf(names: string[]): string {
  return names.length < 2
    ? (names[0] ?? '')
    : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`;
}
