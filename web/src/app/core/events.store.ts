import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { ApiService } from './api.service';
import { AppNotification, EventSummary, TechnicianStatus } from './models';
import { RealtimeService } from './realtime.service';

const TERMINAL = new Set(['Completed', 'Cancelled']);

/**
 * Signal-based state for the event lists. Pattern: initial load via REST, then incremental
 * updates from SignalR, and a full reload after every reconnect (self-healing).
 * Provided per feature component (not root) so each screen owns its lifetime.
 */
@Injectable()
export class EventsStore {
  private readonly api = inject(ApiService);
  private readonly realtime = inject(RealtimeService);

  private readonly _events = signal<EventSummary[]>([]);
  private readonly _technicians = signal<TechnicianStatus[]>([]);
  readonly loading = signal(false);

  readonly events = this._events.asReadonly();
  readonly technicians = this._technicians.asReadonly();
  readonly newCount = computed(() => this._events().filter(e => e.status === 'New').length);
  readonly onlineCount = computed(() => this._technicians().filter(t => t.isOnline).length);

  constructor() {
    const destroyRef = inject(DestroyRef);
    this.realtime.notifications$.pipe(takeUntilDestroyed(destroyRef)).subscribe(n => this.apply(n));
    this.realtime.resynced$.pipe(takeUntilDestroyed(destroyRef)).subscribe(() => this.reload(this._technicians().length > 0));
  }

  async reload(withTechnicians = true): Promise<void> {
    this.loading.set(true);
    try {
      this._events.set(await firstValueFrom(this.api.events()));
      if (withTechnicians) this._technicians.set(await firstValueFrom(this.api.technicians()));
    } finally {
      this.loading.set(false);
    }
  }

  private apply(n: AppNotification): void {
    switch (n.type) {
      case 'EventCreated':
      case 'EventUpdated':
        this.upsert(n.payload as EventSummary);
        this.refreshTechnicians();
        break;
      case 'EventAssigned':
      case 'EventUnassigned':
        this.reload(false); // technician view: list membership changed
        break;
      case 'TechnicianPresenceChanged': {
        const p = n.payload as { technicianId: string; isOnline: boolean };
        this._technicians.update(list => list.map(t => (t.id === p.technicianId ? { ...t, isOnline: p.isOnline } : t)));
        break;
      }
    }
  }

  private upsert(e: EventSummary): void {
    this._events.update(list => {
      const rest = list.filter(x => x.id !== e.id);
      return TERMINAL.has(e.status) ? rest : [e, ...rest];
    });
  }

  private refreshTechnicians(): void {
    if (this._technicians().length) firstValueFrom(this.api.technicians()).then(t => this._technicians.set(t)).catch(() => {});
  }
}
