import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { finalize } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { Routing, RoutingAssignee, RoutingChange } from '../core/api/routing.models';
import { RoutingService } from '../core/api/routing.service';
import { Notifier } from '../core/ui/notifier';
import { Icon } from '../shared/ui/icon';
import { PageHeader } from '../shared/ui/page-header';
import { EmptyState, ErrorState } from '../shared/ui/state-panels';

interface Draft {
  isAvailable: boolean;
  links: Set<number>;
}

/**
 * Assignee routing and availability (US-8.2): who can take which sub-category and who is available right now.
 * Edits stay on the screen until "Save routing changes", which sends everything in one request.
 */
@Component({
  selector: 'app-routing-page',
  imports: [DatePipe, EmptyState, ErrorState, Icon, PageHeader],
  templateUrl: './routing-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoutingPage {
  private readonly routingService = inject(RoutingService);
  private readonly notifier = inject(Notifier);

  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly saving = signal(false);
  protected readonly saveError = signal<string | null>(null);
  protected readonly routing = signal<Routing | null>(null);
  private readonly draft = signal<Map<number, Draft>>(new Map());

  /** True when the screen differs from what is saved. */
  protected readonly dirty = computed(() => {
    const saved = this.routing();
    if (!saved) {
      return false;
    }

    const draft = this.draft();
    return saved.assignees.some((assignee) => {
      const edit = draft.get(assignee.id);
      return (
        edit !== undefined &&
        (edit.isAvailable !== assignee.isAvailable ||
          edit.links.size !== assignee.subCategoryIds.length ||
          assignee.subCategoryIds.some((id) => !edit.links.has(id)))
      );
    });
  });

  constructor() {
    this.load();
  }

  protected reload(): void {
    this.load();
  }

  protected isAvailable(assignee: RoutingAssignee): boolean {
    return this.draft().get(assignee.id)?.isAvailable ?? assignee.isAvailable;
  }

  protected handles(assignee: RoutingAssignee, subCategoryId: number): boolean {
    return this.draft().get(assignee.id)?.links.has(subCategoryId) ?? false;
  }

  /** How many Assignees can take this sub-category right now: linked, active and available. */
  protected coverage(subCategoryId: number): number {
    return (this.routing()?.assignees ?? []).filter(
      (assignee) => assignee.isActive && this.isAvailable(assignee) && this.handles(assignee, subCategoryId),
    ).length;
  }

  protected toggleAvailability(assignee: RoutingAssignee): void {
    this.edit(assignee.id, (draft) => ({ ...draft, isAvailable: !draft.isAvailable }));
  }

  protected toggleLink(assignee: RoutingAssignee, subCategoryId: number): void {
    this.edit(assignee.id, (draft) => {
      const links = new Set(draft.links);
      if (links.has(subCategoryId)) {
        links.delete(subCategoryId);
      } else {
        links.add(subCategoryId);
      }
      return { ...draft, links };
    });
  }

  protected discard(): void {
    const saved = this.routing();
    if (saved) {
      this.draft.set(toDraft(saved));
      this.saveError.set(null);
    }
  }

  protected save(): void {
    const saved = this.routing();
    if (!saved || this.saving() || !this.dirty()) {
      return;
    }

    const draft = this.draft();
    const changes: RoutingChange[] = saved.assignees
      .filter((assignee) => assignee.isActive)
      .map((assignee) => {
        const edit = draft.get(assignee.id)!;
        return { id: assignee.id, isAvailable: edit.isAvailable, subCategoryIds: [...edit.links].sort((a, b) => a - b) };
      });

    this.saving.set(true);
    this.saveError.set(null);
    this.routingService
      .save(changes)
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (routing) => {
          this.apply(routing);
          this.notifier.success('Routing changes saved. New requests follow them from now on.');
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          this.saveError.set(Object.values(problem.errors ?? {}).flat()[0] ?? problem.detail ?? 'The changes could not be saved.');
        },
      });
  }

  private edit(id: number, change: (draft: Draft) => Draft): void {
    const current = this.draft().get(id);
    if (!current) {
      return;
    }

    this.draft.update((map) => new Map(map).set(id, change(current)));
  }

  private load(): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.routingService
      .get()
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (routing) => this.apply(routing),
        error: (error: unknown) => this.loadError.set(toApiProblem(error).detail ?? 'The routing could not be loaded.'),
      });
  }

  private apply(routing: Routing): void {
    this.routing.set(routing);
    this.draft.set(toDraft(routing));
  }
}

function toDraft(routing: Routing): Map<number, Draft> {
  return new Map(routing.assignees.map((assignee) => [assignee.id, { isAvailable: assignee.isAvailable, links: new Set(assignee.subCategoryIds) }]));
}
