import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { EventDetails, PRIORITY_LABELS, Priority, STATUS_LABELS, TRIGGER_LABELS, TransferTarget } from '../../core/models';
import { RealtimeService } from '../../core/realtime.service';
import { ToastService } from '../../core/toast.service';

/** Role-specific triggers offered as buttons. The server re-validates every action. */
const UI_TRIGGERS: Record<string, string[]> = {
  Dispatcher: ['ResumeWork', 'Unassign', 'Cancel'],
  Technician: ['StartWork', 'RequestInfo', 'ResumeWork', 'Complete']
};

@Component({
  selector: 'app-event-details',
  imports: [DatePipe, FormsModule, RouterLink],
  template: `
    <a [routerLink]="'/' + (auth.role() === 'Dispatcher' ? 'dispatcher' : 'technician')">→ חזרה לרשימה</a>
    @if (data(); as d) {
      <section class="card">
        <h1>{{ d.event.title }}</h1>
        <p>{{ d.event.description }}</p>
        <div class="meta">
          <span class="badge" [class]="'st-' + d.event.status">{{ status[d.event.status] }}</span>
          <span class="badge" [class]="'prio-' + d.event.priority">{{ priority[d.event.priority] }}</span>
          <span>מקור: {{ d.event.sourceId }}</span>
          <span>טכנאי: {{ d.event.assignedTechnicianName ?? '—' }}</span>
          @if (d.event.latitude) {
            <a target="_blank" rel="noopener" [href]="'https://www.openstreetmap.org/?mlat=' + d.event.latitude + '&mlon=' + d.event.longitude + '#map=17/' + d.event.latitude + '/' + d.event.longitude">📍 מיקום</a>
          }
        </div>

        <div class="actions">
          @for (t of actions(); track t) {
            <button class="btn" [class.danger]="t === 'Cancel'" (click)="fire(t)">{{ triggerLabel[t] }}</button>
          }
          @if (d.event.permittedTriggers.includes('Transfer')) {
            <select #tr (change)="transfer(tr.value); tr.value = ''">
              <option value="">העבר לטכנאי…</option>
              @for (t of technicians(); track t.id) {
                @if (t.id !== d.event.assignedTechnicianId) { <option [value]="t.id">{{ t.isOnline ? '🟢' : '⚪' }} {{ t.displayName }}</option> }
              }
            </select>
          }
          @if (d.event.permittedTriggers.length) {
            <select [ngModel]="d.event.priority" (ngModelChange)="setPriority($event)">
              @for (p of priorities; track p) { <option [value]="p">עדיפות: {{ priority[p] }}</option> }
            </select>
          }
        </div>
      </section>

      <div class="grid two">
        <section class="card">
          <h2>היסטוריית סטטוסים</h2>
          <ol class="timeline">
            @for (h of d.history; track $index) {
              <li>
                <strong>{{ h.fromStatus ? status[h.fromStatus] + ' ← ' : '' }}{{ status[h.toStatus] }}</strong>
                <span class="muted">{{ h.changedAt | date: 'dd/MM/yyyy HH:mm:ss' }} · {{ h.changedBy }}</span>
                @if (h.note) { <div>{{ h.note }}</div> }
              </li>
            }
          </ol>
        </section>
        <section class="card">
          <h2>עדכונים והערות</h2>
          <ul class="comments">
            @for (c of d.comments; track c.id) {
              <li><strong>{{ c.authorName }}</strong> <span class="muted">{{ c.createdAt | date: 'HH:mm dd/MM' }}</span><div>{{ c.text }}</div></li>
            } @empty { <li class="muted">אין עדכונים</li> }
          </ul>
          @if (d.event.permittedTriggers.length) {
            <form (ngSubmit)="addComment()">
              <textarea name="c" [(ngModel)]="comment" rows="2" placeholder="שליחת עדכון לסדרן…"></textarea>
              <button class="btn" type="submit" [disabled]="!comment.trim()">שלח</button>
            </form>
          }
        </section>
      </div>
    } @else if (notFound()) {
      <p class="error">האירוע לא נמצא או שאין לך הרשאה לצפות בו.</p>
    } @else if (loadFailed()) {
      <p class="error">לא ניתן לטעון את האירוע כרגע. נסו שוב בעוד רגע.</p>
    }
  `
})
export class EventDetailsPage {
  /** Bound from the route (:id) via withComponentInputBinding. */
  readonly id = input.required<string>();

  protected readonly auth = inject(AuthService);
  private readonly api = inject(ApiService);
  private readonly toasts = inject(ToastService);
  private readonly router = inject(Router);

  protected readonly data = signal<EventDetails | null>(null);
  protected readonly notFound = signal(false);
  protected readonly loadFailed = signal(false);
  protected readonly technicians = signal<TransferTarget[]>([]);
  protected comment = '';

  protected readonly status = STATUS_LABELS;
  protected readonly priority = PRIORITY_LABELS;
  protected readonly triggerLabel = TRIGGER_LABELS;
  protected readonly priorities: Priority[] = ['Low', 'Normal', 'High', 'Critical'];

  protected readonly actions = computed(() => {
    const d = this.data();
    const role = this.auth.role();
    if (!d || !role) return [];
    return UI_TRIGGERS[role].filter(t => d.event.permittedTriggers.includes(t));
  });

  constructor() {
    effect(() => { this.load(this.id()); });
    firstValueFrom(this.api.transferTargets()).then(t => this.technicians.set(t)).catch(() => {});

    // Live refresh when something happens to this event, and after a reconnect (events may
    // have been missed while disconnected).
    const realtime = inject(RealtimeService);
    const destroyRef = inject(DestroyRef);
    realtime.notifications$.pipe(takeUntilDestroyed(destroyRef)).subscribe(n => {
      const p = n.payload as { id?: string; eventId?: string };
      if ((p?.id ?? p?.eventId) === this.id()) this.load(this.id());
    });
    realtime.resynced$.pipe(takeUntilDestroyed(destroyRef)).subscribe(() => this.load(this.id()));
  }

  private async load(id: string): Promise<void> {
    try {
      this.data.set(await firstValueFrom(this.api.event(id)));
      this.notFound.set(false);
      this.loadFailed.set(false);
    } catch (e) {
      const status = e instanceof HttpErrorResponse ? e.status : 0;
      if (status === 401) return; // the auth interceptor signs the user out
      if (status === 403 || status === 404) {
        // No longer allowed to see it (e.g. transferred to another technician): drop the stale
        // copy and go back to the list.
        this.data.set(null);
        this.notFound.set(true);
        this.toasts.show({ title: 'אין לך יותר גישה לאירוע', body: 'ייתכן שהאירוע הועבר לטכנאי אחר.' });
        await this.router.navigateByUrl(this.auth.homeFor(this.auth.role()));
        return;
      }
      // Transient failure (network, 5xx): keep what is on screen and say it may be out of date.
      this.loadFailed.set(this.data() === null);
      this.toasts.show({ title: 'תקלת תקשורת', body: 'הנתונים במסך עשויים להיות לא עדכניים.', kind: 'error' });
    }
  }

  protected async fire(trigger: string): Promise<void> {
    const needsNote = trigger === 'Cancel' || trigger === 'RequestInfo';
    const note = needsNote ? prompt(trigger === 'Cancel' ? 'סיבת הביטול:' : 'איזה מידע חסר?') ?? undefined : undefined;
    if (needsNote && !note) return;
    await this.run(this.api.fire(this.id(), trigger, note));
  }

  protected transfer(techId: string): Promise<void> {
    return techId ? this.run(this.api.transfer(this.id(), techId)) : Promise.resolve();
  }

  protected setPriority(p: Priority): Promise<void> {
    return this.run(this.api.setPriority(this.id(), p));
  }

  protected async addComment(): Promise<void> {
    await this.run(this.api.comment(this.id(), this.comment.trim()));
    this.comment = '';
  }

  private async run(op: ReturnType<ApiService['fire']>): Promise<void> {
    try {
      await firstValueFrom(op);
      await this.load(this.id());
    } catch (e: any) {
      this.toasts.show({ title: 'הפעולה נכשלה', body: e?.error?.detail ?? e?.message, kind: 'error' });
      await this.load(this.id());
    }
  }
}
