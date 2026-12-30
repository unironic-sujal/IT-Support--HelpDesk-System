export interface RoutingAssignee {
  id: number;
  fullName: string;
  email: string;
  department: string | null;
  isActive: boolean;
  isAvailable: boolean;
  openRequests: number;
  lastAssignedAt: string | null;
  subCategoryIds: number[];
}

export interface RoutingSubCategory {
  id: number;
  name: string;
  requiresApproval: boolean;
}

export interface Routing {
  assignees: RoutingAssignee[];
  subCategories: RoutingSubCategory[];
}

/** What changes for one Assignee. A part that is left out stays as it is. */
export interface RoutingChange {
  id: number;
  isAvailable?: boolean;
  subCategoryIds?: number[];
}
