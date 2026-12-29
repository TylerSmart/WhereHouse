import {
  AfterViewInit,
  Component,
  ElementRef,
  OnDestroy,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';

interface BarcodeDetectorLike {
  detect: (source: HTMLVideoElement) => Promise<{ rawValue?: string }[]>;
}

interface WindowWithBarcodeDetector extends Window {
  BarcodeDetector?: new (opts?: { formats?: string[] }) => BarcodeDetectorLike;
}

interface ZxingScannerControlsLike {
  stop: () => void;
}

/** Universal live camera scanner supporting native BarcodeDetector with lazy @zxing/browser fallback. */
@Component({
  selector: 'app-camera-barcode-scanner',
  templateUrl: './camera-barcode-scanner.component.html',
  styleUrl: './camera-barcode-scanner.component.scss',
  imports: [MatButtonModule, MatIconModule, MatProgressSpinnerModule, MatTooltipModule],
})
export class CameraBarcodeScannerComponent implements AfterViewInit, OnDestroy {
  readonly mode = input<'single' | 'continuous'>('single');
  readonly label = input<string>('Align barcode or QR sticker inside the frame');

  readonly codeScanned = output<string>();
  readonly closed = output<void>();

  private readonly hostEl = inject(ElementRef<HTMLElement>);
  readonly videoRef = viewChild<ElementRef<HTMLVideoElement>>('videoEl');

  protected readonly starting = signal<boolean>(true);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly videoDevices = signal<MediaDeviceInfo[]>([]);
  protected readonly currentDeviceIndex = signal<number>(0);
  protected readonly hasTorch = signal<boolean>(false);
  protected readonly torchEnabled = signal<boolean>(false);
  protected readonly lastScannedCode = signal<string | null>(null);
  protected readonly usingFallbackEngine = signal<boolean>(false);

  private mediaStream: MediaStream | null = null;
  private nativeTimer: ReturnType<typeof setInterval> | null = null;
  private zxingControls: ZxingScannerControlsLike | null = null;
  private readonly recentHits = new Map<string, number>();
  private destroyed = false;

  ngAfterViewInit(): void {
    void this.startCamera();
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    this.stopAll();
  }

  async startCamera(deviceId?: string): Promise<void> {
    this.stopAll();
    this.starting.set(true);
    this.errorMessage.set(null);

    if (typeof navigator === 'undefined' || !navigator.mediaDevices?.getUserMedia) {
      this.starting.set(false);
      this.errorMessage.set(
        'Camera access is not supported in this browser/context (requires HTTPS).',
      );
      return;
    }

    try {
      const videoConstraints: MediaTrackConstraints = deviceId
        ? { deviceId: { exact: deviceId }, width: { ideal: 1280 }, height: { ideal: 720 } }
        : { facingMode: { ideal: 'environment' }, width: { ideal: 1280 }, height: { ideal: 720 } };

      const stream = await navigator.mediaDevices.getUserMedia({ video: videoConstraints });
      if (this.destroyed) {
        stream.getTracks().forEach((t) => t.stop());
        return;
      }

      this.mediaStream = stream;
      const track = stream.getVideoTracks()[0];
      const capabilities =
        track && typeof track.getCapabilities === 'function'
          ? (track.getCapabilities() as { torch?: boolean })
          : undefined;
      this.hasTorch.set(Boolean(capabilities?.torch));

      const devices = await navigator.mediaDevices.enumerateDevices().catch(() => []);
      const cams = devices.filter((d) => d.kind === 'videoinput');
      this.videoDevices.set(cams);
      if (deviceId && cams.length > 0) {
        const idx = cams.findIndex((c) => c.deviceId === deviceId);
        if (idx >= 0) this.currentDeviceIndex.set(idx);
      }

      const videoEl = this.videoRef()?.nativeElement;
      if (videoEl) {
        videoEl.srcObject = stream;
        await videoEl.play().catch(() => undefined);
      }

      this.starting.set(false);
      await this.startDecoding(stream, videoEl);
    } catch {
      this.starting.set(false);
      this.errorMessage.set('Unable to access camera. Please check browser camera permissions.');
    }
  }

  async switchCamera(): Promise<void> {
    const cams = this.videoDevices();
    if (cams.length <= 1) {
      return;
    }
    const nextIndex = (this.currentDeviceIndex() + 1) % cams.length;
    this.currentDeviceIndex.set(nextIndex);
    await this.startCamera(cams[nextIndex].deviceId);
  }

  async toggleTorch(): Promise<void> {
    const track = this.mediaStream?.getVideoTracks()[0];
    if (!track || !this.hasTorch()) {
      return;
    }
    const nextState = !this.torchEnabled();
    try {
      await track.applyConstraints({
        advanced: [{ torch: nextState } as MediaTrackConstraintSet],
      });
      this.torchEnabled.set(nextState);
    } catch {
      // Torch constraint rejected on this hardware
    }
  }

  stopAndClose(): void {
    this.stopAll();
    this.closed.emit();
  }

  private async startDecoding(
    stream: MediaStream,
    videoEl: HTMLVideoElement | undefined,
  ): Promise<void> {
    const NativeDetector = (window as WindowWithBarcodeDetector).BarcodeDetector;
    if (NativeDetector && videoEl) {
      this.usingFallbackEngine.set(false);
      try {
        const detector = new NativeDetector({
          formats: ['qr_code', 'ean_13', 'ean_8', 'upc_a', 'upc_e', 'code_128', 'code_39', 'itf'],
        });

        this.nativeTimer = setInterval(async () => {
          if (this.destroyed || !videoEl || videoEl.readyState < 2) {
            return;
          }
          try {
            const hits = await detector.detect(videoEl);
            if (hits.length > 0 && hits[0].rawValue) {
              this.handleDetectedCode(hits[0].rawValue);
            }
          } catch {
            // Frame decode skipped
          }
        }, 180);
        return;
      } catch {
        // Fall through to @zxing/browser if native BarcodeDetector throws on format init
      }
    }

    if (!videoEl) {
      return;
    }

    this.usingFallbackEngine.set(true);
    try {
      const zxing = await import('@zxing/browser');
      if (this.destroyed) {
        return;
      }
      const reader = new zxing.BrowserMultiFormatReader();
      this.zxingControls = await reader.decodeFromStream(stream, videoEl, (result) => {
        if (result) {
          this.handleDetectedCode(result.getText());
        }
      });
    } catch {
      if (!this.destroyed && !this.errorMessage()) {
        this.errorMessage.set('Barcode decoder failed to initialize in this browser.');
      }
    }
  }

  private handleDetectedCode(raw: string): void {
    const code = raw.trim();
    if (!code || this.destroyed) {
      return;
    }

    const now = Date.now();
    const prevTime = this.recentHits.get(code) ?? 0;
    if (now - prevTime < 2500) {
      return;
    }
    this.recentHits.set(code, now);
    this.lastScannedCode.set(code);

    if (typeof navigator !== 'undefined' && typeof navigator.vibrate === 'function') {
      navigator.vibrate(45);
    }

    if (this.mode() === 'single') {
      this.stopAll();
    }

    this.codeScanned.emit(code);
  }

  private stopAll(): void {
    if (this.nativeTimer) {
      clearInterval(this.nativeTimer);
      this.nativeTimer = null;
    }
    if (this.zxingControls) {
      try {
        this.zxingControls.stop();
      } catch {
        // Ignore stop error
      }
      this.zxingControls = null;
    }
    if (this.mediaStream) {
      this.mediaStream.getTracks().forEach((t) => t.stop());
      this.mediaStream = null;
    }
    this.torchEnabled.set(false);
    void this.hostEl;
  }
}
