import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { AuthService } from '../../core/auth.service';

@Component({
  selector: 'app-login',
  imports: [FormsModule],
  template: `
    <section class="card narrow">
      <h1>כניסה למערכת</h1>
      <form (ngSubmit)="submit()">
        <label>שם משתמש
          <select name="user" [(ngModel)]="userName">
            <option value="dispatcher">dispatcher – סדרנית</option>
            <option value="tech1">tech1 – טכנאי</option>
            <option value="tech2">tech2 – טכנאית</option>
            <option value="tech3">tech3 – טכנאי</option>
          </select>
        </label>
        <label>סיסמה <input name="password" type="password" [(ngModel)]="password" autocomplete="current-password" /></label>
        @if (error()) { <p class="error">{{ error() }}</p> }
        <button class="btn" type="submit" [disabled]="busy()">כניסה</button>
      </form>
      <p class="muted">משתמשי דמו, סיסמה: Demo123!. בסביבת ייצור הכניסה מתבצעת מול ה-IdP הארגוני (OIDC).</p>
    </section>
  `
})
export class Login {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected userName = 'dispatcher';
  protected password = 'Demo123!';
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);

  async submit(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      const s = await this.auth.login(this.userName, this.password);
      await this.router.navigateByUrl(this.auth.landingFor(s.role, this.route.snapshot.queryParamMap.get('returnUrl')));
    } catch {
      this.error.set('שם משתמש או סיסמה שגויים');
    } finally {
      this.busy.set(false);
    }
  }
}
