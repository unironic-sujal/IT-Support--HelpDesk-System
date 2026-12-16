import { convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { DEFAULT_AUDIT_FILTERS } from '../../core/api/audit.models';
import {
  auditFiltersFromParams,
  auditParamsFromFilters,
  sameAuditFilters,
} from './audit-query-params';

describe('Audit log query parameters', () => {
  it('reads the area, the action, the dates and the search from the URL, always starting on the first page', () => {
    const filters = auditFiltersFromParams(
      convertToParamMap({
        area: 'users',
        action: 'UserDeactivated',
        from: '2026-12-01',
        to: '2026-12-15',
        search: 'priya',
      }),
      { ...DEFAULT_AUDIT_FILTERS, page: 2, pageSize: 50 },
    );

    expect(filters).toEqual({
      page: 1,
      pageSize: 50,
      area: 'users',
      action: 'UserDeactivated',
      from: '2026-12-01',
      to: '2026-12-15',
      search: 'priya',
    });
  });

  it('falls back to "all" for an area, an action or a date it does not know', () => {
    expect(
      auditFiltersFromParams(
        convertToParamMap({
          area: 'everything',
          action: 'DropTables',
          from: 'yesterday',
          to: '2026-13',
        }),
      ),
    ).toEqual(DEFAULT_AUDIT_FILTERS);
  });

  it('writes only what narrows the log', () => {
    expect(auditParamsFromFilters(DEFAULT_AUDIT_FILTERS)).toEqual({
      area: null,
      action: null,
      from: null,
      to: null,
      search: null,
    });
    expect(
      auditParamsFromFilters({ ...DEFAULT_AUDIT_FILTERS, action: 'PasswordSet', search: ' x ' }),
    ).toMatchObject({ action: 'PasswordSet', search: 'x' });
  });

  it('sees two sets of filters as the same log whatever page they are on', () => {
    expect(sameAuditFilters({ ...DEFAULT_AUDIT_FILTERS, page: 5 }, DEFAULT_AUDIT_FILTERS)).toBe(
      true,
    );
    expect(
      sameAuditFilters(DEFAULT_AUDIT_FILTERS, { ...DEFAULT_AUDIT_FILTERS, action: 'PasswordSet' }),
    ).toBe(false);
  });
});
