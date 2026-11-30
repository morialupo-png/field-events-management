import { Routes } from '@angular/router';
import { roleGuard } from './core/role.guard';

export const routes: Routes = [
  { path: 'login', loadComponent: () => import('./features/login/login').then(m => m.Login) },
  {
    path: 'dispatcher',
    canActivate: [roleGuard('Dispatcher')],
    children: [
      { path: '', loadComponent: () => import('./features/dispatcher/dashboard').then(m => m.Dashboard) },
      { path: 'events/:id', loadComponent: () => import('./features/events/event-details').then(m => m.EventDetailsPage) }
    ]
  },
  {
    path: 'technician',
    canActivate: [roleGuard('Technician')],
    children: [
      { path: '', loadComponent: () => import('./features/technician/my-events').then(m => m.MyEvents) },
      { path: 'events/:id', loadComponent: () => import('./features/events/event-details').then(m => m.EventDetailsPage) }
    ]
  },
  { path: '', pathMatch: 'full', redirectTo: 'login' },
  { path: '**', redirectTo: 'login' }
];
