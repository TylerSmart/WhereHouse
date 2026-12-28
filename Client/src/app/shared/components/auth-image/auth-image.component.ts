import { DestroyRef, Component, effect, inject, input, signal } from '@angular/core';
import { Subscription } from 'rxjs';
import { MatIconModule } from '@angular/material/icon';
import { AuthMediaService } from '../../../core/services/media/auth-media.service';

/** Renders an authenticated API image via HttpClient blob + ObjectURL with graceful icon fallback. */
@Component({
  selector: 'app-auth-image',
  templateUrl: './auth-image.component.html',
  styleUrl: './auth-image.component.scss',
  imports: [MatIconModule],
})
export class AuthImageComponent {
  private readonly authMediaService = inject(AuthMediaService);
  private readonly destroyRef = inject(DestroyRef);

  readonly src = input<string | null | undefined>(null);
  readonly alt = input<string>('');
  readonly imgClass = input<string>('');
  readonly fallbackIcon = input<string>('image');
  readonly loading = input<'lazy' | 'eager'>('lazy');

  protected readonly resolvedUrl = signal<string | null>(null);
  protected readonly failed = signal<boolean>(false);

  private activeSub: Subscription | null = null;

  constructor() {
    effect(() => {
      const targetSrc = this.src();
      this.activeSub?.unsubscribe();
      this.failed.set(false);

      if (!targetSrc) {
        this.resolvedUrl.set(null);
        return;
      }

      this.activeSub = this.authMediaService.resolveUrl(targetSrc).subscribe((url) => {
        this.resolvedUrl.set(url);
        if (!url) {
          this.failed.set(true);
        }
      });
    });

    this.destroyRef.onDestroy(() => {
      this.activeSub?.unsubscribe();
    });
  }

  protected onImageError(): void {
    this.failed.set(true);
    this.resolvedUrl.set(null);
  }
}
