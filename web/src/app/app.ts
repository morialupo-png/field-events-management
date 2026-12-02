import { Component, effect, inject } from '@angular/core';
import { Router, RouterLink, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';
import { PushService } from './core/push.service';
import { RealtimeService } from './core/realtime.service';
import { ToastService } from './core/toast.service';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink],
  template: `
    <header class="topbar">
      <a class="brand" [routerLink]="auth.homeFor(auth.role())">ניהול אירועי שטח</a>
      @if (auth.session(); as s) {
        <span class="conn" [class]="realtime.status()" [title]="'חיבור בזמן אמת: ' + realtime.status()">
          ● {{ statusLabel() }}
        </span>
        @switch (push.state()) {
          @case ('subscribed') { <span class="muted">🔔 התראות פעילות גם כשהדפדפן סגור</span> }
          @case ('denied') { <span class="muted">🔕 התראות חסומות בדפדפן</span> }
          @case ('unsupported') { <span class="muted">הדפדפן אינו תומך בהתראות</span> }
          @case ('disabled-on-server') { <span class="muted">Web Push לא הוגדר בשרת</span> }
          @default { <button class="btn small" (click)="push.enable()">🔔 קבל התראות גם כשהדפדפן סגור</button> }
        }
        <span class="user">{{ s.displayName }}</span>
        <button class="btn small ghost" (click)="logout()">יציאה</button>
      }
    </header>

    <main><router-outlet /></main>

    <div class="toasts" aria-live="polite">
      @for (t of toasts.toasts(); track t.id) {
        <div class="toast" [class.error]="t.kind === 'error'" (click)="open(t.link); toasts.dismiss(t.id)">
          <strong>{{ t.title }}</strong>
          @if (t.body) { <div>{{ t.body }}</div> }
        </div>
      }
    </div>
  `
})
export class App {
  protected readonly auth = inject(AuthService);
  protected readonly realtime = inject(RealtimeService);
  protected readonly push = inject(PushService);
  protected readonly toasts = inject(ToastService);
  private readonly router = inject(Router);

  constructor() {
    // Connect real-time + refresh push subscription whenever a user is signed in.
    effect(() => {
      if (this.auth.isLoggedIn()) {
        this.realtime.start();
        this.push.refresh().catch(err => console.warn('push refresh failed', err));
      } else {
        this.realtime.stop();
      }
    });

    this.realtime.notifications$.subscribe(n => {
      if (!n.title) return; // presence updates etc. are silent
      this.toasts.show({ title: n.title, body: n.body, link: n.url });
      // Tab open but in the background: the server sees us as "online" (SignalR), so it won't send
      // Web Push - raise the OS notification locally through the service worker instead.
      if (document.hidden && Notification?.permission === 'granted') {
        navigator.serviceWorker?.getRegistration().then(r => r?.showNotification(n.title, { body: n.body, data: { url: n.url }, tag: n.url }));
      }
    });
  }

  protected statusLabel(): string {
    return { connected: 'מחובר', connecting: 'מתחבר…', reconnecting: 'מתחבר מחדש…', disconnected: 'מנותק' }[this.realtime.status()];
  }

  protected open(link?: string): void {
    if (link) this.router.navigateByUrl(link);
  }

  protected async logout(): Promise<void> {
    await this.push.unbind().catch(err => console.warn('push unbind failed', err));
    this.auth.logout();
  }
}
