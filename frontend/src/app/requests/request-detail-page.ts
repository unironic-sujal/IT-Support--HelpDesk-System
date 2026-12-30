import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, linkedSignal, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { distinctUntilChanged, finalize, forkJoin, map } from 'rxjs';
import { toApiProblem } from '../core/api/api-problem';
import { HistoryEntry, RequestAction, RequestDetail } from '../core/api/requests.models';
import { RequestsService } from '../core/api/requests.service';
import { AuthService } from '../core/auth/auth.service';
import { formatSlaShort } from '../core/format/duration';
import { slaView } from '../core/format/sla';
import { Now } from '../core/time/now';
import { Notifier } from '../core/ui/notifier';
import { PriorityBadge } from '../shared/badges/priority-badge';
import { StatusBadge } from '../shared/badges/status-badge';
import { Icon } from '../shared/ui/icon';
import { EmptyState, ErrorState } from '../shared/ui/state-panels';
import { SLA_TONE_TEXT } from '../shared/ui/sla-text';
import { ApproverType, HoldReason } from '../core/api/requests.models';
import { AssignCard } from './detail/assign-card';
import { AttachmentsCard } from './attachments/attachments-card';
import { ConversationPanel } from './detail/conversation-panel';
import { PriorityCard } from './detail/priority-card';
import { RatingCard } from './detail/rating-card';
import { ReassignAskCard } from './detail/reassign-ask-card';
import { RequestHistory } from './detail/request-history';
import { WorkflowPanel, WorkflowPanelKind } from './detail/workflow-panel';
import { vpnEndDate } from './new-request-rules';

const HOLD_NOTICES: Record<HoldReason, string> = {
  Approval: 'This request is on hold until it is approved. Work resumes as soon as the approval is recorded.',
  Information: 'Support is waiting for more information from you. Reply on the request to move it forward.',
  ThirdParty: 'This request is waiting on an outside party. It stays on hold until they respond.',
};

const STAFF_HOLD_NOTICES: Record<HoldReason, string> = {
  Approval: 'Waiting for the approval. The SLA clock is paused and work resumes once it is recorded.',
  Information: 'Waiting for the requester to reply. The SLA clock is paused. Resume work when they answer.',
  ThirdParty: 'Waiting for an outside party. The SLA clock is paused until you resume work.',
};

/** The question was answered, so nobody should be told to wait for the answer or to give it again. */
const ANSWERED_NOTICE = 'You have replied. Support will read your answer and carry on with the request.';
const STAFF_ANSWERED_NOTICE = 'The requester has replied. The SLA clock stays paused until you resume work.';

const APPROVER_ROLE: Record<ApproverType, string> = {
  ReportingManager: 'Reporting manager',
  AdminFallback: 'Admin (the requester has no reporting manager)',
  Admin: 'Admin',
};

@Component({
  selector: 'app-request-detail-page',
  imports: [AssignCard, AttachmentsCard, ConversationPanel, DatePipe, EmptyState, ErrorState, Icon, PriorityBadge, PriorityCard, RatingCard, ReassignAskCard, RequestHistory, RouterLink, StatusBadge, WorkflowPanel],
  templateUrl: './request-detail-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RequestDetailPage {
  private readonly route = inject(ActivatedRoute);
  private readonly requestsService = inject(RequestsService);
  private readonly auth = inject(AuthService);
  private readonly notifier = inject(Notifier);
  private readonly now = inject(Now);

  private readonly assignCard = viewChild(AssignCard);

  protected readonly loading = signal(true);
  protected readonly notFound = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly detail = signal<RequestDetail | null>(null);
  protected readonly history = signal<HistoryEntry[]>([]);
  /** The open inline panel (hold, resolve, reopen), if any. */
  protected readonly panel = signal<WorkflowPanelKind | null>(null);
  protected readonly acting = signal(false);
  protected readonly actionError = signal<string | null>(null);
  /** Bumped after a change so the conversation fetches the comment the change added. */
  protected readonly conversationKey = signal(0);

  protected readonly backPath = computed(() => {
    const user = this.auth.user();
    if (user?.role === 'Admin') {
      return '/admin/requests';
    }

    return user ? this.auth.landingPath(user.role) : '/login';
  });

  protected readonly backLabel = computed(() => {
    switch (this.auth.user()?.role) {
      case 'Assignee':
        return 'Back to Assigned Requests';
      case 'Admin':
        return 'Back to All Requests';
      default:
        return 'Back to My Requests';
    }
  });

  /** Apart from the request, so a new message updates the notice without resetting a form that is half filled in. */
  private readonly requesterReplied = linkedSignal(() => this.detail()?.requesterReplied ?? false);

  protected readonly holdNotice = computed(() => {
    const request = this.detail();
    if (!request?.holdReason) {
      return null;
    }

    const staff = request.actions.includes('Resume');
    if (this.requesterReplied()) {
      return staff ? STAFF_ANSWERED_NOTICE : ANSWERED_NOTICE;
    }

    return (staff ? STAFF_HOLD_NOTICES : HOLD_NOTICES)[request.holdReason];
  });

  protected readonly sla = computed(() => {
    const request = this.detail();
    return request ? slaView(request.sla, request.status, this.now.value()) : null;
  });

  protected readonly slaToneText = SLA_TONE_TEXT;

  /** The request on screen. It changes when a link opens another request while this page is already showing one. */
  private requestId = 0;
  /** Counts loads, so a slow answer for the request that was left behind cannot replace the one now on screen. */
  private loads = 0;

  constructor() {
    // The router keeps this page alive when only the id in the address changes (a notification, a link in a comment),
    // so the id is followed, not read once.
    this.route.paramMap
      .pipe(
        map((params) => Number(params.get('id'))),
        distinctUntilChanged(),
        takeUntilDestroyed(),
      )
      .subscribe((id) => this.open(id));
  }

  protected approverRole(type: ApproverType): string {
    return APPROVER_ROLE[type];
  }

  /** The last day of the VPN access: the date saved on resolution, or else the day it would end if approved. */
  protected vpnEnd(request: RequestDetail): { date: string; planned: boolean } | null {
    if (request.vpnExpiryDate) {
      return { date: request.vpnExpiryDate, planned: false };
    }

    const planned = request.vpnStartDate && request.vpnDurationMonths ? vpnEndDate(request.vpnStartDate, request.vpnDurationMonths) : null;
    return planned ? { date: planned, planned: true } : null;
  }

  protected slaTarget(request: RequestDetail): string {
    return `${formatSlaShort(request.slaTargetMinutes)} (${request.priority})`;
  }

  protected can(action: RequestAction): boolean {
    return this.detail()?.actions.includes(action) ?? false;
  }

  protected openPanel(kind: WorkflowPanelKind): void {
    this.actionError.set(null);
    this.panel.set(this.panel() === kind ? null : kind);
  }

  /** From "asks to reassign" to the list of people it can go to. */
  protected chooseAssignee(): void {
    this.panel.set(null);
    this.assignCard()?.focusList();
  }

  /** Start work and Resume work need no words, so they go straight through. */
  protected move(toStatus: 'InProgress', done: string): void {
    const request = this.detail();
    if (!request || this.acting()) {
      return;
    }

    this.acting.set(true);
    this.actionError.set(null);
    this.requestsService
      .changeStatus(request.id, { toStatus, rowVersion: request.rowVersion })
      .pipe(finalize(() => this.acting.set(false)))
      .subscribe({
        next: (updated) => {
          this.notifier.success(done);
          this.applyChange(updated);
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          this.actionError.set(problem.detail ?? 'The change could not be saved.');
          if (problem.status === 409) {
            this.refresh();
          }
        },
      });
  }

  /** The request after a change: show it, close the panel, and fetch what the change wrote (history, comment). */
  protected applyChange(updated: RequestDetail): void {
    this.detail.set(updated);
    this.panel.set(null);
    this.conversationKey.update((value) => value + 1);
    this.requestsService.getHistory(updated.id).subscribe((history) => this.history.set(history));
  }

  /** Reload quietly (no loading state) after the request changed under the user. */
  protected refresh(): void {
    const id = this.requestId;
    forkJoin({ detail: this.requestsService.getById(id), history: this.requestsService.getHistory(id) }).subscribe({
      next: ({ detail, history }) => {
        if (id !== this.requestId) {
          return;
        }

        this.detail.set(detail);
        this.history.set(history);
        this.conversationKey.update((value) => value + 1);
      },
    });
  }

  /** A message can hand the turn to the other side: ask the server whose it is now. */
  protected refreshTurn(): void {
    const id = this.requestId;
    if (this.detail()?.holdReason !== 'Information') {
      return;
    }

    this.requestsService.getById(id).subscribe({
      next: (detail) => {
        if (id === this.requestId) {
          this.requesterReplied.set(detail.requesterReplied);
        }
      },
      // The message is posted and shown. Only the notice stays as it was until the next load.
      error: () => undefined,
    });
  }

  protected reload(): void {
    this.load(this.requestId);
  }

  /** A file was added or removed: the history has a new line for it. */
  protected reloadHistory(): void {
    const id = this.requestId;
    this.requestsService.getHistory(id).subscribe((history) => {
      if (id === this.requestId) {
        this.history.set(history);
      }
    });
  }

  /** Another request: forget everything about the last one before the new one loads. */
  private open(id: number): void {
    this.requestId = id;
    this.detail.set(null);
    this.history.set([]);
    this.panel.set(null);
    this.actionError.set(null);
    this.acting.set(false);
    this.load(id);
  }

  private load(id: number): void {
    const load = ++this.loads;
    this.loading.set(true);
    this.errorMessage.set(null);
    this.notFound.set(false);

    forkJoin({ detail: this.requestsService.getById(id), history: this.requestsService.getHistory(id) })
      .pipe(
        finalize(() => {
          if (load === this.loads) {
            this.loading.set(false);
          }
        }),
      )
      .subscribe({
        next: ({ detail, history }) => {
          if (load !== this.loads) {
            return;
          }

          this.detail.set(detail);
          this.history.set(history);
        },
        error: (error: unknown) => {
          if (load !== this.loads) {
            return;
          }

          const problem = toApiProblem(error);
          if (problem.status === 404) {
            this.notFound.set(true);
          } else {
            this.errorMessage.set(problem.detail ?? 'The request could not be loaded.');
          }
        },
      });
  }
}
