#!/usr/bin/env node
// Demo data that arrives the way real events do: an external source -> Agent -> server.
// Nothing is written to the database directly. After the Agent delivers the events, the
// dispatcher and the technicians bring each one to its demo status through the regular API
// (the same state machine and permissions the UI uses).
//
//   node scripts/seed-demo.mjs            (or: bash scripts/seed-demo.sh)
//
// Env: AGENT_URL (default http://localhost:5200), API_URL (default http://localhost:5100).
// Re-running is safe: the Agent/server de-duplicate by externalId, and status steps that
// were already done are skipped. Requires Node 18+ (built-in fetch). No other dependencies.

const AGENT_URL = process.env.AGENT_URL ?? 'http://localhost:5200';
const API_URL = process.env.API_URL ?? 'http://localhost:5100';
const SOURCE_KEY = process.env.SOURCE_KEY ?? 'dev-source-key-sensor';
const PASSWORD = process.env.DEMO_PASSWORD ?? 'Demo123!';

// Demo users from DbSeeder: tech1 = יוסי, tech2 = רונית, tech3 = אבי.
const TECH = {
  tech1: '22222222-2222-2222-2222-222222222221',
  tech2: '22222222-2222-2222-2222-222222222222',
  tech3: '22222222-2222-2222-2222-222222222223'
};

// target: New | Assigned | InProgress | WaitingForInfo
export const DEMO_EVENTS = [
  { externalId: 'DEMO-001', title: 'תקלה במערכת המיזוג', description: 'מזגן מרכזי בקומה 3 אינו מקרר', latitude: 31.7683, longitude: 35.2137, priority: 'High', target: 'InProgress', tech: 'tech3' },
  { externalId: 'DEMO-002', title: 'תקלה בחיישן טמפרטורה', description: 'החיישן מדווח ערכים לא סבירים', latitude: 31.7712, longitude: 35.2175, priority: 'Normal', target: 'New' },
  { externalId: 'DEMO-003', title: 'תקלה בתקשורת', description: 'אין תקשורת לבקר האתר', latitude: 31.7801, longitude: 35.2240, priority: 'High', target: 'Assigned', tech: 'tech1' },
  { externalId: 'DEMO-004', title: 'תקלה במערכת התאורה', description: 'תאורת חניון כבויה חלקית', latitude: 31.7655, longitude: 35.2093, priority: 'Low', target: 'WaitingForInfo', tech: 'tech2', note: 'באיזו קומה בחניון התאורה כבויה?' },
  { externalId: 'DEMO-005', title: 'דיווח על נזילת מים', description: 'חיישן לחץ זיהה ירידה חדה', latitude: 31.7834, longitude: 35.2166, priority: 'High', target: 'New' }
];

const sleep = ms => new Promise(r => setTimeout(r, ms));

async function call(method, path, token, body) {
  const res = await fetch(API_URL + path, {
    method,
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: body === undefined ? undefined : JSON.stringify(body)
  });
  if (!res.ok) throw new Error(`${method} ${path} -> ${res.status} ${await res.text()}`);
  return res.status === 204 ? null : res.json();
}

async function login(userName) {
  return (await call('POST', '/api/auth/login', null, { userName, password: PASSWORD })).accessToken;
}

/** Step 1: the external source reports every event to the Agent. */
export async function sendToAgent(log = console.log) {
  for (const e of DEMO_EVENTS) {
    const res = await fetch(`${AGENT_URL}/sources/sensor-gateway/events`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-Source-Key': SOURCE_KEY },
      body: JSON.stringify({
        externalId: e.externalId, title: e.title, description: e.description,
        latitude: e.latitude, longitude: e.longitude, priority: e.priority
      })
    });
    if (!res.ok) throw new Error(`Agent rejected ${e.externalId}: ${res.status} ${await res.text()}`);
    log(`Agent accepted ${e.externalId} (${e.title})`);
  }
}

/** Step 2: wait until the Agent delivered all of them, then bring each to its demo status. */
export async function applyStatuses(log = console.log) {
  const dispatcher = await login('dispatcher');
  const techTokens = {};
  const techToken = async t => (techTokens[t] ??= await login(t));

  let byTitle = new Map();
  for (let i = 0; i < 60; i++) {
    const list = await call('GET', '/api/events', dispatcher);
    byTitle = new Map(list.map(e => [e.title, e]));
    if (DEMO_EVENTS.every(d => byTitle.has(d.title))) break;
    await sleep(1000);
  }
  const missing = DEMO_EVENTS.filter(d => !byTitle.has(d.title));
  if (missing.length) throw new Error(`Not delivered by the Agent: ${missing.map(d => d.externalId).join(', ')}`);

  const order = ['New', 'Assigned', 'InProgress', 'WaitingForInfo'];
  for (const d of DEMO_EVENTS) {
    const ev = byTitle.get(d.title);
    const at = order.indexOf(ev.status);
    const want = order.indexOf(d.target);
    if (at < 0 || at >= want) { log(`${d.externalId}: ${ev.status} (no change)`); continue; }
    if (at < 1) await call('POST', `/api/events/${ev.id}/assign`, dispatcher, { technicianId: TECH[d.tech] });
    if (at < 2 && want >= 2) await call('POST', `/api/events/${ev.id}/transitions/StartWork`, await techToken(d.tech), {});
    if (at < 3 && want >= 3) await call('POST', `/api/events/${ev.id}/transitions/RequestInfo`, await techToken(d.tech), { note: d.note });
    log(`${d.externalId}: ${ev.status} -> ${d.target}${d.tech ? ` (${d.tech})` : ''}`);
  }
}

if (import.meta.url === `file://${process.argv[1]}`) {
  try {
    await sendToAgent();
    await applyStatuses();
    console.log('Demo data ready. Log in as dispatcher / Demo123!');
  } catch (err) {
    console.error(err.message);
    process.exit(1);
  }
}
