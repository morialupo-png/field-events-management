import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApiService } from './api.service';

export type PushState = 'unsupported' | 'disabled-on-server' | 'default' | 'denied' | 'subscribed';

/**
 * Mode B (browser closed): Web Push.
 * 1. Register a Service Worker (/push-sw.js) - it lives outside the page and is woken by the browser.
 * 2. Ask permission, subscribe with the server's VAPID public key.
 * 3. Send the subscription (endpoint + keys) to the API, which stores it per user/device.
 * Re-run on every login so the device is bound to the user currently signed in.
 */
@Injectable({ providedIn: 'root' })
export class PushService {
  private readonly api = inject(ApiService);
  readonly state = signal<PushState>('default');

  get supported(): boolean {
    return 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
  }

  /** Silent refresh: if permission was already granted, (re)subscribe without prompting. */
  async refresh(): Promise<void> {
    if (!this.supported) { this.state.set('unsupported'); return; }
    if (Notification.permission === 'denied') { this.state.set('denied'); return; }
    if (Notification.permission === 'granted') await this.subscribe(false);
  }

  /**
   * On logout: unbind this device from the user, so a shared device does not keep receiving the
   * previous user's notifications (event titles/addresses) after they signed out.
   * Must run while the token is still valid.
   */
  async unbind(): Promise<void> {
    if (!this.supported || Notification.permission !== 'granted') return;
    const reg = await navigator.serviceWorker.getRegistration('/push-sw.js');
    const sub = await reg?.pushManager.getSubscription();
    if (sub) await firstValueFrom(this.api.deletePushSubscription(sub.endpoint));
  }

  /** Must be called from a user gesture (button click) - browsers block unsolicited prompts. */
  async enable(): Promise<void> {
    await this.subscribe(true);
  }

  private async subscribe(prompt: boolean): Promise<void> {
    if (!this.supported) { this.state.set('unsupported'); return; }
    const { publicKey, enabled } = await firstValueFrom(this.api.vapidKey());
    if (!enabled) { this.state.set('disabled-on-server'); return; }

    if (prompt && Notification.permission === 'default') {
      const p = await Notification.requestPermission();
      if (p !== 'granted') { this.state.set(p === 'denied' ? 'denied' : 'default'); return; }
    }
    if (Notification.permission !== 'granted') return;

    const reg = await navigator.serviceWorker.register('/push-sw.js');
    await navigator.serviceWorker.ready;
    const sub = (await reg.pushManager.getSubscription())
      ?? (await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: urlBase64ToUint8Array(publicKey) }));

    await firstValueFrom(this.api.savePushSubscription(sub.toJSON()));
    this.state.set('subscribed');
  }
}

function urlBase64ToUint8Array(base64: string): Uint8Array<ArrayBuffer> {
  const padding = '='.repeat((4 - (base64.length % 4)) % 4);
  const raw = atob((base64 + padding).replace(/-/g, '+').replace(/_/g, '/'));
  const out = new Uint8Array(new ArrayBuffer(raw.length));
  for (let i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
  return out;
}
