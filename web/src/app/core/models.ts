export type Role = 'Dispatcher' | 'Technician';
export type EventStatus = 'New' | 'Assigned' | 'InProgress' | 'WaitingForInfo' | 'Completed' | 'Cancelled';
export type Priority = 'Low' | 'Normal' | 'High' | 'Critical';

export interface Session {
  accessToken: string;
  expiresAt: string;
  userId: string;
  displayName: string;
  role: Role;
}

export interface EventSummary {
  id: string;
  title: string;
  description?: string;
  sourceId: string;
  status: EventStatus;
  priority: Priority;
  latitude?: number;
  longitude?: number;
  assignedTechnicianId?: string;
  assignedTechnicianName?: string;
  occurredAt: string;
  createdAt: string;
  updatedAt: string;
  permittedTriggers: string[];
}

export interface StatusChange {
  fromStatus?: EventStatus;
  toStatus: EventStatus;
  trigger?: string;
  changedBy: string;
  changedAt: string;
  note?: string;
}

export interface Comment { id: string; authorName: string; text: string; createdAt: string; }

export interface EventDetails { event: EventSummary; history: StatusChange[]; comments: Comment[]; }

export interface TechnicianStatus { id: string; displayName: string; isOnline: boolean; activeEventCount: number; }
/** Transfer targets: no workload data (that is dispatcher-only). */
export interface TransferTarget { id: string; displayName: string; isOnline: boolean; }

/** Same envelope for SignalR messages and Web Push payloads. */
export interface AppNotification<T = unknown> {
  type: 'EventCreated' | 'EventAssigned' | 'EventUnassigned' | 'EventUpdated' | 'EventCommentAdded'
      | 'ClaimRequested' | 'TechnicianPresenceChanged';
  title: string;
  body: string;
  url: string;
  payload: T;
}

export const STATUS_LABELS: Record<EventStatus, string> = {
  New: 'חדש', Assigned: 'הוקצה', InProgress: 'בטיפול', WaitingForInfo: 'ממתין למידע',
  Completed: 'הושלם', Cancelled: 'בוטל'
};

export const PRIORITY_LABELS: Record<Priority, string> = { Low: 'נמוכה', Normal: 'רגילה', High: 'גבוהה', Critical: 'קריטית' };

export const TRIGGER_LABELS: Record<string, string> = {
  Assign: 'הקצאה', Transfer: 'העברה', Unassign: 'ביטול הקצאה', StartWork: 'התחל טיפול',
  RequestInfo: 'בקש מידע', ResumeWork: 'חזרה לטיפול', Complete: 'סגור כהושלם', Cancel: 'בטל אירוע'
};
