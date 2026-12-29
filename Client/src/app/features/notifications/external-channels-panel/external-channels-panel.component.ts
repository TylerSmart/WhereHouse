import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  CreateNotificationChannelRequest,
  NOTIFICATION_CHANNEL_LABELS,
  NotificationChannelDto,
  NotificationChannelType,
  NotificationChannelTypes,
  NotificationDeliveryLogDto,
} from '../../../core/models/action-center.models';
import { ActionCenterService } from '../../../core/services/action-center/action-center.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { NotificationService } from '../../../core/services/notification/notification.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';

@Component({
  selector: 'app-external-channels-panel',
  imports: [
    DatePipe,
    FormsModule,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatExpansionModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatSlideToggleModule,
  ],
  templateUrl: './external-channels-panel.component.html',
  styleUrl: './external-channels-panel.component.scss',
})
export class ExternalChannelsPanelComponent implements OnInit {
  private readonly actionCenterService = inject(ActionCenterService);
  private readonly notificationService = inject(NotificationService);
  private readonly authService = inject(AuthService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly NotificationChannelTypes = NotificationChannelTypes;
  protected readonly NOTIFICATION_CHANNEL_LABELS = NOTIFICATION_CHANNEL_LABELS;
  protected readonly isAdmin = computed(() => {
    const user = this.authService.currentUser();
    return Boolean(user?.isAdmin || user?.role === 'Admin');
  });

  protected readonly loading = signal(true);
  protected readonly channels = signal<NotificationChannelDto[]>([]);
  protected readonly deliveries = signal<NotificationDeliveryLogDto[]>([]);
  protected readonly showDeliveryLog = signal(false);
  protected readonly channelFormOpen = signal(false);
  protected readonly haSnippetOpen = signal(false);
  protected readonly isSendingDigest = signal(false);
  protected readonly isTestingChannel = signal<Record<string, boolean>>({});

  protected get homeAssistantYamlSnippet(): string {
    const origin =
      typeof window !== 'undefined' && window.location?.origin
        ? window.location.origin
        : 'http://localhost:5325';
    return [
      'sensor:',
      '  - platform: rest',
      '    name: WhereHouse Inventory Summary',
      `    resource: ${origin}/api/integrations/home-assistant/summary`,
      '    headers:',
      '      Authorization: "Bearer YOUR_WHEREHOUSE_PAT"',
      '    value_template: "{{ value_json.activeItemsCount }}"',
      '    json_attributes:',
      '      - checkedOutCount',
      '      - overdueLoansCount',
      '      - lowStockCount',
      '      - maintenanceDueCount',
      '      - expiringCoverageCount',
      '      - totalEstimatedValue',
      '      - nextDueMaintenance',
      '    scan_interval: 300',
    ].join('\n');
  }

  protected async copyHomeAssistantYaml(): Promise<void> {
    try {
      if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(this.homeAssistantYamlSnippet);
      }
      this.snackBar.open('Home Assistant YAML copied to clipboard.', 'Close', { duration: 3000 });
    } catch {
      this.snackBar.open('Could not access clipboard automatically.', 'Close', { duration: 3000 });
    }
  }

  protected newChannelName = '';
  protected newChannelType: NotificationChannelType = NotificationChannelTypes.Ntfy;
  protected newEndpointUrl = '';
  protected newAccessTokenOrKey = '';
  protected newRecipientOrUserKey = '';
  protected newSmtpHost = '';
  protected newSmtpPort = 587;
  protected newSmtpUsername = '';
  protected newSmtpFromAddress = '';
  protected newSmtpUseSsl = true;
  protected newIsSharedHouseholdChannel = false;

  ngOnInit(): void {
    this.loadChannels();
    this.loadDeliveries();
  }

  protected loadChannels(): void {
    this.actionCenterService
      .getChannels()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (list) => {
          this.channels.set(list);
          this.loading.set(false);
        },
        error: (err) => {
          this.loading.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to load channels.'), 'Close', {
            duration: 4000,
          });
        },
      });
  }

  protected loadDeliveries(): void {
    this.actionCenterService
      .getRecentDeliveries(25)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (list) => this.deliveries.set(list),
        error: () => {
          // Non-fatal
        },
      });
  }

  protected sendDigestNow(): void {
    if (this.isSendingDigest()) {
      return;
    }

    this.isSendingDigest.set(true);
    this.actionCenterService
      .sendDigest({ coverageWindowDays: 30 })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.isSendingDigest.set(false);
          this.notificationService.refreshUnreadCountSafe();
          const summary =
            res.channelsTargeted > 0
              ? `Digest sent! Targeted ${res.channelsTargeted} channels (${res.successCount} succeeded).`
              : 'Digest notification recorded.';
          this.snackBar.open(summary, 'Close', { duration: 4000 });
          this.loadDeliveries();
        },
        error: (err) => {
          this.isSendingDigest.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to dispatch digest.'), 'Close', {
            duration: 4000,
          });
        },
      });
  }

  protected saveNewChannel(): void {
    if (!this.newChannelName.trim()) {
      this.snackBar.open('Please enter a channel name.', 'Close', { duration: 3000 });
      return;
    }

    const req: CreateNotificationChannelRequest = {
      name: this.newChannelName.trim(),
      channelType: this.newChannelType,
      isEnabled: true,
      isSharedHouseholdChannel: this.newIsSharedHouseholdChannel,
      endpointUrl: this.newEndpointUrl.trim() || null,
      accessTokenOrKey: this.newAccessTokenOrKey.trim() || null,
      recipientOrUserKey: this.newRecipientOrUserKey.trim() || null,
      smtpHost: this.newSmtpHost.trim() || null,
      smtpPort: this.newSmtpPort,
      smtpUsername: this.newSmtpUsername.trim() || null,
      smtpFromAddress: this.newSmtpFromAddress.trim() || null,
      smtpUseSsl: this.newSmtpUseSsl,
    };

    this.actionCenterService
      .createChannel(req)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.snackBar.open('Notification channel created.', 'Close', { duration: 3000 });
          this.channelFormOpen.set(false);
          this.resetChannelForm();
          this.loadChannels();
        },
        error: (err) =>
          this.snackBar.open(apiErrorMessage(err, 'Failed to create channel.'), 'Close', {
            duration: 4000,
          }),
      });
  }

  protected testChannel(channelId: string): void {
    this.isTestingChannel.update((m) => ({ ...m, [channelId]: true }));
    this.actionCenterService
      .sendTestNotification(channelId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (log) => {
          this.isTestingChannel.update((m) => ({ ...m, [channelId]: false }));
          this.snackBar.open(
            `Test ${log.success ? 'succeeded' : 'failed'}: ${log.responseSummary || 'Done'}`,
            'Close',
            { duration: 4500 },
          );
          this.loadChannels();
          this.loadDeliveries();
        },
        error: (err) => {
          this.isTestingChannel.update((m) => ({ ...m, [channelId]: false }));
          this.snackBar.open(apiErrorMessage(err, 'Failed to test channel.'), 'Close', {
            duration: 4000,
          });
        },
      });
  }

  protected toggleChannelEnabled(channel: NotificationChannelDto): void {
    this.actionCenterService
      .updateChannel(channel.id, {
        name: channel.name,
        channelType: channel.channelType,
        isEnabled: !channel.isEnabled,
        isSharedHouseholdChannel: channel.isSharedHouseholdChannel,
        endpointUrl: channel.endpointUrl,
        recipientOrUserKey: channel.recipientOrUserKey,
        smtpHost: channel.smtpHost,
        smtpPort: channel.smtpPort,
        smtpUsername: channel.smtpUsername,
        smtpFromAddress: channel.smtpFromAddress,
        smtpUseSsl: channel.smtpUseSsl,
        notifyOnOverdueLoans: channel.notifyOnOverdueLoans,
        notifyOnMaintenanceDue: channel.notifyOnMaintenanceDue,
        notifyOnExpiringWarranties: channel.notifyOnExpiringWarranties,
        notifyOnLowStock: channel.notifyOnLowStock,
        enableWeeklyDigest: channel.enableWeeklyDigest,
        digestDayOfWeek: channel.digestDayOfWeek,
        digestHourUtc: channel.digestHourUtc,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => this.loadChannels(),
        error: (err) =>
          this.snackBar.open(apiErrorMessage(err, 'Failed to update channel.'), 'Close', {
            duration: 4000,
          }),
      });
  }

  protected deleteChannel(channelId: string): void {
    const channel = this.channels().find((c) => c.id === channelId);
    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Notification Channel',
        message: channel
          ? `Are you sure you want to delete "${channel.name}"?`
          : 'Are you sure you want to delete this notification channel?',
        confirmText: 'Delete',
        isDestructive: true,
      },
    });

    confirmRef
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((confirmed) => {
        if (!confirmed) {
          return;
        }

        this.actionCenterService
          .deleteChannel(channelId)
          .pipe(takeUntilDestroyed(this.destroyRef))
          .subscribe({
            next: () => {
              this.snackBar.open('Channel deleted.', 'Close', { duration: 3000 });
              this.loadChannels();
            },
            error: (err) =>
              this.snackBar.open(apiErrorMessage(err, 'Failed to delete channel.'), 'Close', {
                duration: 4000,
              }),
          });
      });
  }

  private resetChannelForm(): void {
    this.newChannelName = '';
    this.newChannelType = NotificationChannelTypes.Ntfy;
    this.newEndpointUrl = '';
    this.newAccessTokenOrKey = '';
    this.newRecipientOrUserKey = '';
    this.newSmtpHost = '';
    this.newSmtpPort = 587;
    this.newSmtpUsername = '';
    this.newSmtpFromAddress = '';
    this.newSmtpUseSsl = true;
    this.newIsSharedHouseholdChannel = false;
  }
}
