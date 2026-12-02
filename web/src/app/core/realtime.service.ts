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
 */
@Injectable({ providedIn: 'root' })
export class RealtimeService {
  private readonly auth = inject(AuthService);
  private connection?: HubConnection;
  private retryTimer?: ReturnType<typeof setTimeout>;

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
    this.connection.onclose(() => this.status.set('disconnected'));

    this.status.set('connecting');
    try {
      await this.connection.start();
      this.status.set('connected');
    } catch (e) {
      this.status.set('disconnected');
      console.error('SignalR connection failed', e);
      // Retry only while still signed in: after logout the token is gone and a retry would loop on 401.
      if (this.auth.isLoggedIn()) this.retryTimer = setTimeout(() => this.start(), 5000);
    }
  }

  async stop(): Promise<void> {
    clearTimeout(this.retryTimer);
    await this.connection?.stop();
    this.connection = undefined;
  }
}
