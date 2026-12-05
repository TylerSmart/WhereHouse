import { Service, signal } from '@angular/core';
import { PrintableLabelItem } from '../../models/qrcode.models';

/** Holds preselected labels passed from inventory actions when navigating to Label Studio. */
@Service()
export class LabelQueueService {
  private readonly pendingLabels = signal<PrintableLabelItem[]>([]);

  /** Queues one or more labels to pre-populate Label Studio when it loads. */
  enqueueLabels(labels: PrintableLabelItem[]): void {
    if (labels.length === 0) {
      return;
    }
    this.pendingLabels.update((current) => [...current, ...labels]);
  }

  /** Returns queued labels and clears the buffer so they are only consumed once. */
  consumePendingLabels(): PrintableLabelItem[] {
    const queued = this.pendingLabels();
    if (queued.length > 0) {
      this.pendingLabels.set([]);
    }
    return queued;
  }
}
