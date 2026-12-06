// End-to-end flow in a real browser, against a running system (scripts/run-demo.sh):
//  1. dispatcher logs in
//  2. demo events are sent through the Agent and appear live on the dispatcher screen (no refresh)
//  3. the demo statuses are applied and the dispatcher screen follows live
//  4. dispatcher assigns an event to a technician from the screen
//  5. technician logs in and sees the assigned event (and only her own events)
//  6. technician starts work; the dispatcher screen updates live
//  7. a link to the event opened while logged out (as from a Web Push click) leads back to it after login
//  8. the app's Service Worker: a push message shows a notification, and clicking it opens the event
//     (the push is dispatched inside the worker; delivery by a real push service is not part of this test)
// A screenshot is saved after every step (SHOTS_DIR, default screenshots/e2e).
//
//   node e2e/full-flow.mjs        (needs: npm install --no-save playwright; a fresh database)
import { mkdirSync } from 'node:fs';
import { chromium } from 'playwright';
import { DEMO_EVENTS, sendToAgent, applyStatuses } from '../scripts/seed-demo.mjs';

const WEB = process.env.WEB_URL ?? 'http://localhost:4200';
const SHOTS = process.env.SHOTS_DIR ?? 'screenshots/e2e';
const TIMEOUT = 30_000;
const RONIT = '22222222-2222-2222-2222-222222222222'; // tech2
const FLOW_EVENT = 'דיווח על נזילת מים';               // arrives as New, assigned in step 4

mkdirSync(SHOTS, { recursive: true });
// Full Chromium in new headless mode: the headless shell has no notifications (step 8).
const browser = await chromium.launch({ channel: 'chromium', headless: true });
const step = (n, text) => console.log(`[${n}] ${text}`);
const shot = (page, name) => page.screenshot({ path: `${SHOTS}/${name}.png`, fullPage: true });

async function login(page, user, route) {
  await page.goto(`${WEB}/login`);
  await page.locator('select[name="user"]').selectOption(user);
  await page.locator('input[name="password"]').fill('Demo123!');
  await page.locator('button[type="submit"]').click();
  await page.waitForURL(`**/${route}`, { timeout: TIMEOUT });
  await page.locator('.conn.connected').waitFor({ timeout: TIMEOUT });
}

const row = (page, title) => page.locator('tbody tr', { has: page.locator(`a:text-is("${title}")`) });
const expectStatus = (page, title, label) =>
  row(page, title).locator('.badge[class*="st-"]', { hasText: label }).waitFor({ timeout: TIMEOUT });

try {
  const ctxOpts = { viewport: { width: 1440, height: 900 }, locale: 'he-IL' };
  const dispCtx = await browser.newContext(ctxOpts);
  const disp = await dispCtx.newPage();

  await login(disp, 'dispatcher', 'dispatcher');
  await disp.getByText('אין אירועים פעילים').waitFor({ timeout: TIMEOUT });
  await shot(disp, '01-dispatcher-login');
  step(1, 'dispatcher logged in, live connection up, no events yet');

  // 2. The external source sends the events to the Agent; they show up on the already-open
  //    screen without a reload.
  await sendToAgent(m => step(2, m));
  for (const e of DEMO_EVENTS) await row(disp, e.title).waitFor({ timeout: TIMEOUT });
  await shot(disp, '02-events-arrived-live');
  step(2, 'all 5 events appeared on the dispatcher screen without a reload');

  // 3. Each event reaches its demo status (through the API, by the dispatcher and the
  //    technicians); the dispatcher screen follows live.
  await applyStatuses(m => step(3, m));
  await expectStatus(disp, 'תקלה במערכת המיזוג', 'בטיפול');
  await expectStatus(disp, 'תקלה בתקשורת', 'הוקצה');
  await expectStatus(disp, 'תקלה במערכת התאורה', 'ממתין למידע');
  await expectStatus(disp, FLOW_EVENT, 'חדש');
  await disp.waitForTimeout(500);
  await shot(disp, '03-demo-statuses-live');
  step(3, 'all 5 events visible live with their statuses');

  // 4. Assign from the dashboard.
  await row(disp, FLOW_EVENT).locator('select').selectOption(RONIT);
  await expectStatus(disp, FLOW_EVENT, 'הוקצה');
  await row(disp, FLOW_EVENT).getByText('רונית').waitFor({ timeout: TIMEOUT });
  await shot(disp, '04-dispatcher-assigned');
  step(4, `"${FLOW_EVENT}" assigned to רונית`);

  // 5. Technician (separate browser session) sees only her events, including the new one.
  const techCtx = await browser.newContext(ctxOpts);
  const tech = await techCtx.newPage();
  await login(tech, 'tech2', 'technician');
  const card = tech.locator('a.event-card', { hasText: FLOW_EVENT });
  await card.waitFor({ timeout: TIMEOUT });
  await tech.locator('a.event-card', { hasText: 'תקלה במערכת התאורה' }).waitFor({ timeout: TIMEOUT });
  if (await tech.locator('a.event-card', { hasText: 'תקלה במערכת המיזוג' }).count())
    throw new Error('technician sees an event assigned to someone else');
  await shot(tech, '05-technician-my-events');
  step(5, 'technician sees the assigned event (and not other technicians\' events)');

  const eventPath = await card.getAttribute('href');

  // 6. Technician starts work; the dispatcher's open screen updates by itself.
  await card.click();
  await tech.getByRole('button', { name: 'התחל טיפול' }).click();
  await tech.locator('.badge.st-InProgress').first().waitFor({ timeout: TIMEOUT });
  await shot(tech, '06-technician-started-work');
  await expectStatus(disp, FLOW_EVENT, 'בטיפול');
  await shot(disp, '07-dispatcher-status-updated');
  step(6, 'status changed by technician, dispatcher screen updated live');

  // 7. Not logged in (new browser session), open the event's link as a Web Push click does:
  //    login first, then straight to that event - not to the home screen.
  const pushCtx = await browser.newContext({ ...ctxOpts, permissions: ['notifications'] });
  const fromPush = await pushCtx.newPage();
  await fromPush.goto(`${WEB}${eventPath}`);
  await fromPush.waitForURL('**/login?returnUrl=*', { timeout: TIMEOUT });
  await fromPush.locator('select[name="user"]').selectOption('tech2');
  await fromPush.locator('input[name="password"]').fill('Demo123!');
  await shot(fromPush, '08-login-from-push-link');
  await fromPush.locator('button[type="submit"]').click();
  await fromPush.waitForURL(`**${eventPath}`, { timeout: TIMEOUT });
  await fromPush.getByRole('heading', { name: FLOW_EVENT }).waitFor({ timeout: TIMEOUT });
  await shot(fromPush, '09-event-after-login');
  step(7, 'login from an event link returned to that event');

  // 8. Service Worker (web/public/push-sw.js), the part that runs when a push arrives.
  //    The message has the same JSON shape the server sends (checked in WebPushDeliveryTests).
  await fromPush.goto(`${WEB}/technician`);
  await fromPush.locator('a.event-card').first().waitFor({ timeout: TIMEOUT });
  await fromPush.evaluate(async () => {
    await navigator.serviceWorker.register('/push-sw.js');
    await navigator.serviceWorker.ready;
    if (!navigator.serviceWorker.controller)
      await new Promise(r => navigator.serviceWorker.addEventListener('controllerchange', r, { once: true }));
  });
  const sw = pushCtx.serviceWorkers().find(w => w.url().endsWith('/push-sw.js'))
    ?? await pushCtx.waitForEvent('serviceworker', { timeout: TIMEOUT });
  const shown = await sw.evaluate(async (url) => {
    const message = { type: 'EventAssigned', title: 'הוקצה לך אירוע: דיווח על נזילת מים', body: 'עדיפות: גבוהה', url };
    const push = new PushEvent('push', { data: JSON.stringify(message) });
    let done; push.waitUntil = p => { done = p; };   // capture the handler's work, as the browser would
    self.dispatchEvent(push);
    await done;
    const [n] = await self.registration.getNotifications();
    return n && { title: n.title, body: n.body, url: n.data?.url };
  }, eventPath);
  if (!shown || shown.url !== eventPath || !shown.title.includes(FLOW_EVENT))
    throw new Error(`Service Worker did not show the expected notification: ${JSON.stringify(shown)}`);
  step(8, `notification shown by the Service Worker: "${shown.title}"`);

  // Click on that notification. A synthetic click carries no user gesture, so focus() is
  // stubbed for the test; navigation is the Service Worker's own code.
  await Promise.all([
    fromPush.waitForURL(`**${eventPath}`, { timeout: TIMEOUT }),
    sw.evaluate(async () => {
      WindowClient.prototype.focus = async function () { return this; };
      const [n] = await self.registration.getNotifications();
      const click = new NotificationEvent('notificationclick', { notification: n });
      let done; click.waitUntil = p => { done = p; };
      self.dispatchEvent(click);
      await done;
    })
  ]);
  await fromPush.getByRole('heading', { name: FLOW_EVENT }).waitFor({ timeout: TIMEOUT });
  await shot(fromPush, '10-event-from-notification-click');
  step(8, 'clicking the notification opened the event');

  console.log(`E2E passed. Screenshots in ${SHOTS}`);
} catch (err) {
  console.error('E2E failed:', err.message);
  process.exitCode = 1;
} finally {
  await browser.close();
}
