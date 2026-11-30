import { Injectable, signal } from '@angular/core';

export interface Toast { id: number; title: string; body?: string; link?: string; kind: 'info' | 'error'; }

@Injectable({ providedIn: 'root' })
export class ToastService {
  private seq = 0;
  readonly toasts = signal<Toast[]>([]);

  show(t: Omit<Toast, 'id' | 'kind'> & { kind?: Toast['kind'] }, ms = 6000): void {
    const toast: Toast = { kind: 'info', ...t, id: ++this.seq };
    this.toasts.update(list => [toast, ...list].slice(0, 5));
    setTimeout(() => this.dismiss(toast.id), ms);
  }

  dismiss(id: number): void {
    this.toasts.update(list => list.filter(t => t.id !== id));
  }
}
