import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Role, Session } from './models';

const KEY = 'fe.session';

/**
 * Holds the JWT for the current tab. sessionStorage (not localStorage) limits the token's
 * lifetime to the tab; the server enforces everything, the client only uses the role for routing/UI.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly _session = signal<Session | null>(this.restore());

  readonly session = this._session.asReadonly();
  readonly isLoggedIn = computed(() => this._session() !== null);
  readonly role = computed<Role | null>(() => this._session()?.role ?? null);

  async login(userName: string, password: string): Promise<Session> {
    const s = await firstValueFrom(this.http.post<Session>('/api/auth/login', { userName, password }));
    sessionStorage.setItem(KEY, JSON.stringify(s));
    this._session.set(s);
    return s;
  }

  logout(): void {
    sessionStorage.removeItem(KEY);
    this._session.set(null);
    this.router.navigateByUrl('/login');
  }

  /** Signed in and the token has not expired yet (the server would reject an expired one). */
  hasValidToken(): boolean {
    const s = this._session();
    return !!s && new Date(s.expiresAt) > new Date();
  }

  token(): string | null {
    return this._session()?.accessToken ?? null;
  }

  homeFor(role: Role | null): string {
    return role === 'Dispatcher' ? '/dispatcher' : role === 'Technician' ? '/technician' : '/login';
  }

  /**
   * Where to go after login: the requested address only if it is a local path inside this
   * role's own area (no other origin, no other role's screens); otherwise the home screen.
   * The event screen itself still gets 403/404 from the API for an event the user may not see.
   */
  landingFor(role: Role | null, returnUrl: string | null | undefined): string {
    const home = this.homeFor(role);
    if (!returnUrl || !returnUrl.startsWith('/') || returnUrl.startsWith('//') || returnUrl.includes('\\')) return home;
    return returnUrl === home || returnUrl.startsWith(home + '/') ? returnUrl : home;
  }

  private restore(): Session | null {
    try {
      const s = JSON.parse(sessionStorage.getItem(KEY) ?? 'null') as Session | null;
      return s && new Date(s.expiresAt) > new Date() ? s : null;
    } catch {
      return null;
    }
  }
}
