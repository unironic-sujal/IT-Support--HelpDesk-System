import { describe, expect, it } from 'vitest';
import { Routing, RoutingAssignee } from '../core/api/routing.models';
import {
  DEFAULT_ROUTING_FILTERS,
  coverage,
  filterAssignees,
  listOf,
  newGaps,
} from './routing-rules';

const person = (
  id: number,
  fullName: string,
  patch: Partial<RoutingAssignee> = {},
): RoutingAssignee => ({
  id,
  fullName,
  email: `${fullName.toLowerCase()}@helpdesk.local`,
  department: null,
  isActive: true,
  isAvailable: true,
  openRequests: 0,
  lastAssignedAt: null,
  subCategoryIds: [],
  ...patch,
});

const sam = person(1, 'Sam', { openRequests: 5, subCategoryIds: [1, 2] });
const neha = person(2, 'Neha', { openRequests: 2, isAvailable: false, subCategoryIds: [1] });
const omar = person(3, 'Omar', { openRequests: 2, isActive: false, subCategoryIds: [2] });
const everyone = [sam, neha, omar];
const names = (list: RoutingAssignee[]) => list.map((item) => item.fullName);

describe('routing rules', () => {
  it('counts only active and available people as cover', () => {
    expect(coverage(everyone, 1)).toBe(1);
    expect(coverage(everyone, 2)).toBe(1);
    expect(coverage(everyone, 2, sam.id)).toBe(0);
  });

  it('names the sub-categories a change leaves with nobody, and not the ones that had nobody before', () => {
    const routing: Routing = {
      assignees: everyone,
      subCategories: [
        { id: 1, name: 'Hardware', requiresApproval: false },
        { id: 2, name: 'VPN Access', requiresApproval: true },
        { id: 3, name: 'Printers', requiresApproval: false },
      ],
    };

    expect(newGaps(routing, { ...sam, isAvailable: false })).toEqual(['Hardware', 'VPN Access']);
    expect(newGaps(routing, { ...sam, subCategoryIds: [1] })).toEqual(['VPN Access']);
    expect(newGaps(routing, { ...neha, isAvailable: true })).toEqual([]);
  });

  it('filters by availability, sub-category and words, and sorts', () => {
    const show = (patch: Partial<typeof DEFAULT_ROUTING_FILTERS>) =>
      names(filterAssignees(everyone, { ...DEFAULT_ROUTING_FILTERS, ...patch }));

    expect(show({})).toEqual(['Neha', 'Omar', 'Sam']);
    expect(show({ availability: 'available' })).toEqual(['Sam']);
    expect(show({ availability: 'unavailable' })).toEqual(['Neha']);
    expect(show({ availability: 'inactive' })).toEqual(['Omar']);
    expect(show({ subCategoryId: 1 })).toEqual(['Neha', 'Sam']);
    expect(show({ search: ' OMAR@help ' })).toEqual(['Omar']);
    expect(show({ sort: 'busiest' })).toEqual(['Sam', 'Neha', 'Omar']);
    expect(show({ sort: 'freest' })).toEqual(['Neha', 'Omar', 'Sam']);
  });

  it('writes a list the way people do', () => {
    expect([listOf([]), listOf(['A']), listOf(['A', 'B']), listOf(['A', 'B', 'C'])]).toEqual([
      '',
      'A',
      'A and B',
      'A, B and C',
    ]);
  });
});
