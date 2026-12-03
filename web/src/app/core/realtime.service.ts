import { Injectable, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { AuthService } from './auth.service';
import { AppNotification } from './models';

export type ConnectionStatus = 'disconnected' | 'connecting' | 'connected' | 'reconnecting';

/**
 * Mode A (browser open): a single SignalR connection per tab.
 * - The JWT is passed via accessTokenFactory (query string for WebSockets).
 * - Automatic reconnect with back-off; after a reconnect we emit `resynced` so stores reload
 *   from the REST API and nothing missed during the gap is lost (the DB is the source of truth).
 * - When the built-in reconnect gives up (long outage), we keep retrying with a capped back-off
 *   for as long as the user is signed in with a valid token. An expired token logs the user out.
 */
@Injectable({ providedIn: 'root' })
export class RealtimeService {
  private readonly auth = inject(AuthService);
  private connection?: HubConnection;
  private retryTimer?: ReturnType<typeof setTimeout>;
  private stopping = false;
  private attempt = 0;

  readonly status = signal<ConnectionStatus>('disconnected');
  readonly notifications$ = new Subject<AppNotification>();
  readonly resynced$ = new Subject<void>();

  async start(): Promise<void> {
    if (!this.auth.isLoggedIn()) return;
    if (this.connection && this.connection.state !== HubConnectionState.Disconnected) return;

    this.connection = new HubConnectionBuilder()
      .withUrl('/hubs/notifications', { accessTokenFactory: () => this.auth.token() ?? '' })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(LogLevel.Warning)
      .build();

    this.connection.on('notification', (n: AppNotification) => this.notifications$.next(n));
    this.connection.onreconnecting(() => this.status.set('reconnecting'));
    this.connection.onreconnected(() => { this.status.set('connected'); this.resynced$.next(); });
    // Fires after the automatic reconnect gave up, or when the server closed the connection.
    this.connection.onclose(() => {
      this.status.set('disconnected');
      if (!this.stopping) this.scheduleRestart();
    });

    this.status.set('connecting');
    try {
      await this.connection.start();
      this.status.set('connected');
      // Back after a gap: reload from the API so nothing missed while disconnected is lost.
      if (this.attempt > 0) this.resynced$.next();
      this.attempt = 0;
    } catch (e) {
      this.status.set('disconnected');
      console.error('SignalR connection failed', e);
      this.scheduleRestart();
    }
  }

  async stop(): Promise<void> {
    this.stopping = true;
    clearTimeout(this.retryTimer);
    try {
      await this.connection?.stop();
    } finally {
      this.connection = undefined;
      this.stopping = false;
      this.attempt = 0;
    }
  }

  /** Retry only while signed in: after logout there is no token, and an expired one would loop on 401. */
  private scheduleRestart(): void {
    clearTimeout(this.retryTimer);
    if (!this.auth.isLoggedIn()) return;
    if (!this.auth.hasValidToken()) {
      this.auth.logout();
      return;
    }
    const capped = Math.min(30_000, 2_000 * 2 ** this.attempt);
    this.attempt++;
    this.retryTimer = setTimeout(() => this.start(), capped * (0.8 + Math.random() * 0.2));
  }
}
