import { APIRequestContext, expect } from '@playwright/test';
import { bearer, loginAs } from './api';
import { SubCategory, validHardwareRequest } from './data';
import { apiUrl, assigneeCredentials, users } from './env';

export interface RequestView {
  id: number;
  reference: string;
  status: string;
  holdReason: string | null;
  priority: string;
  assigneeName: string | null;
  rowVersion: string;
  actions: string[];
  sla: { state: string; dueAt: string | null; targetMinutes: number; usedMinutes: number; remainingMinutes: number };
  slaTargetMinutes: number;
  resolvedAt: string | null;
  reopenCount: number;
}

export interface Scenario {
  id: number;
  requester: Record<string, string>;
  assignee: Record<string, string>;
  admin: Record<string, string>;
  assigneeName: string;
}

/**
 * Raises a Hardware (or Outage) request as Ravi. It is assigned automatically; the scenario holds the Assignee's token.
 * A test that cares what the request says passes its own description.
 */
export async function raiseAssigned(
  request: APIRequestContext,
  ipBase: string,
  kind: 'hardware' | 'outage' = 'hardware',
  description?: string,
): Promise<Scenario> {
  const requester = bearer(await loginAs(request, users.requester, `${ipBase}.1`));
  const body =
    kind === 'hardware'
      ? { ...validHardwareRequest(`Workflow check ${Date.now()}`), ...(description ? { description } : {}) }
      : {
          title: `Outage check ${Date.now()}`,
          description: description ?? 'Nobody in the office can send mail.',
          subCategoryId: SubCategory.Outage,
        };

  const response = await request.post(`${apiUrl}/api/requests`, { headers: requester, data: body });
  expect(response.status()).toBe(201);
  const created = (await response.json()) as RequestView;
  expect(created.assigneeName, 'the request should be assigned automatically').toBeTruthy();

  return {
    id: created.id,
    requester,
    assignee: bearer(await loginAs(request, assigneeCredentials(created.assigneeName!), `${ipBase}.2`)),
    admin: bearer(await loginAs(request, users.admin, `${ipBase}.3`)),
    assigneeName: created.assigneeName!,
  };
}

export async function getRequest(request: APIRequestContext, headers: Record<string, string>, id: number): Promise<RequestView> {
  const response = await request.get(`${apiUrl}/api/requests/${id}`, { headers });
  expect(response.status()).toBe(200);
  return (await response.json()) as RequestView;
}

export function changeStatus(
  request: APIRequestContext,
  headers: Record<string, string>,
  id: number,
  body: { toStatus: string; holdReason?: string; comment?: string; rowVersion?: string },
) {
  return request.post(`${apiUrl}/api/requests/${id}/status`, { headers, data: body });
}

/** The Assignee starts the request and resolves it, the way the screens do. Returns the request as it is afterwards. */
export async function resolveAsAssignee(request: APIRequestContext, scenario: Scenario, comment = 'Replaced the part.'): Promise<RequestView> {
  let current = await getRequest(request, scenario.assignee, scenario.id);
  if (current.status === 'New') {
    const started = await changeStatus(request, scenario.assignee, scenario.id, { toStatus: 'InProgress', rowVersion: current.rowVersion });
    expect(started.status(), await started.text()).toBe(200);
    current = (await started.json()) as RequestView;
  }

  const resolved = await changeStatus(request, scenario.assignee, scenario.id, { toStatus: 'Resolved', comment, rowVersion: current.rowVersion });
  expect(resolved.status(), await resolved.text()).toBe(200);
  return (await resolved.json()) as RequestView;
}
