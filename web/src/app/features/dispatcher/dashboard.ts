import { DatePipe } from '@angular/common';
import { Component, OnInit, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { EventsStore } from '../../core/events.store';
import { PRIORITY_LABELS, STATUS_LABELS } from '../../core/models';
import { ToastService } from '../../core/toast.service';

/** Dispatcher dashboard: live list of all active events + technicians' presence and workload. */
@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, DatePipe],
  providers: [EventsStore],
  template: `
    <div class="kpis">
      <div class="kpi"><span>{{ store.events().length }}</span>אירועים פעילים</div>
      <div class="kpi warn"><span>{{ store.newCount() }}</span>ממתינים להקצאה</div>
      <div class="kpi ok"><span>{{ store.onlineCount() }}/{{ store.technicians().length }}</span>טכנאים מחוברים</div>
    </div>

    <div class="grid">
      <section class="card">
        <h2>אירועים פעילים</h2>
        <table>
          <thead><tr><th>כותרת</th><th>מקור</th><th>עדיפות</th><th>סטטוס</th><th>טכנאי</th><th>התקבל</th><th>הקצאה</th></tr></thead>
          <tbody>
            @for (e of store.events(); track e.id) {
              <tr [class]="'p-' + e.priority">
                <td><a [routerLink]="['events', e.id]">{{ e.title }}</a></td>
                <td>{{ e.sourceId }}</td>
                <td><span class="badge" [class]="'prio-' + e.priority">{{ priority[e.priority] }}</span></td>
                <td><span class="badge" [class]="'st-' + e.status">{{ status[e.status] }}</span></td>
                <td>{{ e.assignedTechnicianName ?? '—' }}</td>
                <td>{{ e.createdAt | date: 'HH:mm:ss dd/MM' }}</td>
                <td>
                  @if (e.permittedTriggers.includes('Assign') || e.permittedTriggers.includes('Transfer')) {
                    <select #sel (change)="assign(e.id, sel.value, e.status === 'New'); sel.value = ''">
                      <option value="">{{ e.status === 'New' ? 'הקצה ל…' : 'העבר ל…' }}</option>
                      @for (t of store.technicians(); track t.id) {
                        @if (t.id !== e.assignedTechnicianId) {
                          <option [value]="t.id">{{ t.isOnline ? '🟢' : '⚪' }} {{ t.displayName }}</option>
                        }
                      }
                    </select>
                  }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="7" class="muted">אין אירועים פעילים</td></tr>
            }
          </tbody>
        </table>
      </section>

      <aside class="card">
        <h2>טכנאים</h2>
        <ul class="techs">
          @for (t of store.technicians(); track t.id) {
            <li>
              <span class="dot" [class.on]="t.isOnline"></span>
              {{ t.displayName }}
              <span class="muted">{{ t.isOnline ? 'מחובר' : 'לא מחובר' }} · {{ t.activeEventCount }} אירועים</span>
            </li>
          }
        </ul>
        <p class="muted">ניתן להקצות לטכנאי גם כשאינו מחובר – הוא יקבל Web Push.</p>
      </aside>
    </div>
  `
})
export class Dashboard implements OnInit {
  protected readonly store = inject(EventsStore);
  private readonly api = inject(ApiService);
  private readonly toasts = inject(ToastService);
  protected readonly status = STATUS_LABELS;
  protected readonly priority = PRIORITY_LABELS;

  ngOnInit(): void {
    this.store.reload();
  }

  protected async assign(eventId: string, technicianId: string, isNew: boolean): Promise<void> {
    if (!technicianId) return;
    try {
      await firstValueFrom(isNew ? this.api.assign(eventId, technicianId) : this.api.transfer(eventId, technicianId));
    } catch (e: any) {
      this.toasts.show({ title: 'הפעולה נכשלה', body: e?.error?.detail ?? '', kind: 'error' });
    }
  }
}
