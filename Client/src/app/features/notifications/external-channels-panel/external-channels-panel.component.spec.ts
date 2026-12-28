import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { ActionCenterService } from '../../../core/services/action-center/action-center.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { NotificationService } from '../../../core/services/notification/notification.service';
import { ExternalChannelsPanelComponent } from './external-channels-panel.component';

describe('ExternalChannelsPanelComponent', () => {
  let fixture: ComponentFixture<ExternalChannelsPanelComponent>;
  let component: ExternalChannelsPanelComponent;

  const mockActionCenterService = {
    getChannels: vi.fn(() => of([])),
    getRecentDeliveries: vi.fn(() => of([])),
    sendDigest: vi.fn(() =>
      of({
        channelsTargeted: 0,
        successCount: 0,
        failureCount: 0,
        digestSubject: 'Digest',
        digestBodyPreview: 'All clear',
        deliveries: [],
      }),
    ),
    createChannel: vi.fn(() => of({})),
    sendTestNotification: vi.fn(() => of({})),
    updateChannel: vi.fn(() => of({})),
    deleteChannel: vi.fn(() => of(undefined)),
  };

  const mockNotificationService = {
    refreshUnreadCountSafe: vi.fn(),
  };

  const mockSnackBar = { open: vi.fn() };

  beforeEach(async () => {
    mockActionCenterService.getChannels.mockClear();
    mockActionCenterService.sendDigest.mockClear();
    mockNotificationService.refreshUnreadCountSafe.mockClear();

    await TestBed.configureTestingModule({
      imports: [ExternalChannelsPanelComponent],
      providers: [
        { provide: ActionCenterService, useValue: mockActionCenterService },
        { provide: NotificationService, useValue: mockNotificationService },
        {
          provide: AuthService,
          useValue: { currentUser: () => ({ isAdmin: true, role: 'Admin' }) },
        },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ExternalChannelsPanelComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads channels/deliveries and refreshes unread notifications on manual digest', () => {
    expect(mockActionCenterService.getChannels).toHaveBeenCalledTimes(1);
    expect(mockActionCenterService.getRecentDeliveries).toHaveBeenCalledTimes(1);

    component['sendDigestNow']();
    expect(mockActionCenterService.sendDigest).toHaveBeenCalledTimes(1);
    expect(mockNotificationService.refreshUnreadCountSafe).toHaveBeenCalledTimes(1);
  });

  it('toggles Home Assistant REST sensor snippet and creates GenericWebhook channels', () => {
    expect(component['haSnippetOpen']()).toBe(false);
    component['haSnippetOpen'].set(true);
    fixture.detectChanges();

    expect(component['homeAssistantYamlSnippet']).toContain(
      '/api/integrations/home-assistant/summary',
    );

    component['newChannelName'] = 'Home Assistant Webhook';
    component['newChannelType'] = 5;
    component['newEndpointUrl'] = 'https://ha.example.com/api/webhook/wh';
    component['newAccessTokenOrKey'] = 'secret-key';
    component['saveNewChannel']();

    expect(mockActionCenterService.createChannel).toHaveBeenCalledWith(
      expect.objectContaining({
        name: 'Home Assistant Webhook',
        channelType: 5,
        endpointUrl: 'https://ha.example.com/api/webhook/wh',
        accessTokenOrKey: 'secret-key',
      }),
    );
  });
});
