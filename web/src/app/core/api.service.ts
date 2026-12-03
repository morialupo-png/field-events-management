import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { EventDetails, EventSummary, Priority, TechnicianStatus, TransferTarget } from './models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  events() { return this.http.get<EventSummary[]>('/api/events'); }
  event(id: string) { return this.http.get<EventDetails>(`/api/events/${id}`); }
  /** Dispatcher only: includes each technician's workload. */
  technicians() { return this.http.get<TechnicianStatus[]>('/api/technicians'); }
  transferTargets() { return this.http.get<TransferTarget[]>('/api/technicians/transfer-targets'); }

  assign(id: string, technicianId: string) { return this.http.post<void>(`/api/events/${id}/assign`, { technicianId }); }
  transfer(id: string, toTechnicianId: string, note?: string) {
    return this.http.post<void>(`/api/events/${id}/transfer`, { toTechnicianId, note });
  }
  fire(id: string, trigger: string, note?: string) { return this.http.post<void>(`/api/events/${id}/transitions/${trigger}`, { note }); }
  setPriority(id: string, priority: Priority) { return this.http.put<void>(`/api/events/${id}/priority`, { priority }); }
  comment(id: string, text: string) { return this.http.post<void>(`/api/events/${id}/comments`, { text }); }
  requestClaim(id: string) { return this.http.post<void>(`/api/events/${id}/claim-requests`, {}); }

  vapidKey() { return this.http.get<{ publicKey: string; enabled: boolean }>('/api/push/vapid-public-key'); }
  savePushSubscription(sub: PushSubscriptionJSON) { return this.http.post<void>('/api/push/subscriptions', sub); }
  deletePushSubscription(endpoint: string) { return this.http.delete<void>('/api/push/subscriptions', { params: { endpoint } }); }
}
