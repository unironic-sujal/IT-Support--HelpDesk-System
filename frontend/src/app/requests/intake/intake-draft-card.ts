import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { IntakeDraft, IntakeMissing } from '../../core/api/ai.models';
import { SubCategory } from '../../core/api/requests.models';
import { formatSlaTarget } from '../../core/format/duration';
import { PriorityBadge } from '../../shared/badges/priority-badge';
import { Icon } from '../../shared/ui/icon';

/**
 * The request the assistant has put together so far. It is read-only: the Requester changes things by chatting or in the form,
 * and nothing is saved until they submit the form (US-11.1 AC4).
 */
@Component({
  selector: 'app-intake-draft-card',
  imports: [DatePipe, Icon, PriorityBadge],
  templateUrl: './intake-draft-card.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class IntakeDraftCard {
  readonly draft = input.required<IntakeDraft>();
  readonly missing = input.required<IntakeMissing[]>();
  readonly ready = input.required<boolean>();
  /** The sub-category from the catalog, for the priority, the SLA and the approval it brings. Null while none is chosen. */
  readonly subCategory = input<SubCategory | null>(null);
  readonly label = input.required<string>();

  /** The user wants the draft in the form. */
  readonly use = output<void>();

  protected readonly formatSlaTarget = formatSlaTarget;

  /** The details that are filled in, in the order the form shows them. */
  protected readonly details = computed(() => {
    const draft = this.draft();
    const rows: { testId: string; label: string; value: string; mono: boolean }[] = [];
    if (draft.assetTag) {
      rows.push({ testId: 'asset-tag', label: 'Asset tag', value: draft.assetTag, mono: true });
    }
    if (draft.deviceType) {
      rows.push({
        testId: 'device-type',
        label: 'Device type',
        value: draft.deviceType,
        mono: false,
      });
    }
    if (draft.targetSystem) {
      rows.push({
        testId: 'target-system',
        label: 'Target system',
        value: draft.targetSystem,
        mono: false,
      });
    }
    if (draft.vpnDurationMonths) {
      rows.push({
        testId: 'vpn-months',
        label: 'Duration',
        value: draft.vpnDurationMonths === 1 ? '1 month' : `${draft.vpnDurationMonths} months`,
        mono: false,
      });
    }
    if (draft.vpnReason) {
      rows.push({
        testId: 'vpn-reason',
        label: 'Business justification',
        value: draft.vpnReason,
        mono: false,
      });
    }
    return rows;
  });

  protected approvalNote(subCategory: SubCategory): string {
    return subCategory.requiresApproval
      ? 'Your reporting manager approves it first, or an Admin if you have none.'
      : 'No manager approval needed.';
  }
}
