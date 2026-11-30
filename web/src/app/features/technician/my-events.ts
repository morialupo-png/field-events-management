import { DatePipe } from '@angular/common';
import { Component, OnInit, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EventsStore } from '../../core/events.store';
import { PRIORITY_LABELS, STATUS_LABELS } from '../../core/models';

/** Technician: only events assigned to me (the API scopes the data - this screen cannot see others). */
@Component({
  selector: 'app-my-events',
  imports: [RouterLink, DatePipe],
  providers: [EventsStore],
  template: `
    <section class="card">
      <h2>האירועים שלי</h2>
      <div class="cards">
        @for (e of store.events(); track e.id) {
          <a class="event-card" [routerLink]="['events', e.id]" [class]="'p-' + e.priority">
            <strong>{{ e.title }}</strong>
            <span class="badge" [class]="'st-' + e.status">{{ status[e.status] }}</span>
            <span class="badge" [class]="'prio-' + e.priority">{{ priority[e.priority] }}</span>
            <small class="muted">{{ e.createdAt | date: 'HH:mm dd/MM' }} · {{ e.sourceId }}</small>
          </a>
        } @empty {
          <p class="muted">אין אירועים פתוחים המוקצים לך.</p>
        }
      </div>
    </section>
  `
})
export class MyEvents implements OnInit {
  protected readonly store = inject(EventsStore);
  protected readonly status = STATUS_LABELS;
  protected readonly priority = PRIORITY_LABELS;

  ngOnInit(): void {
    this.store.reload(false);
  }
}
