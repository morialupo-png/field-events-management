# Field Event Management System

מערכת לניהול אירועי שטח בזמן אמת: **Agent** שקולט אירועים ממקורות שונים, **שרת מרכזי** (ASP.NET Core 10) שמנהל את הלוגיקה, ה-State Machine וההרשאות, ו-**ממשק Angular 20** נפרד לסדרן ולטכנאי, עם עדכונים בזמן אמת (SignalR) והתראות גם כשהדפדפן סגור (Web Push).

📐 **מסמך ארכיטקטורה מלא, כולל נימוקים ו-Trade-offs:** [PDF](docs/Submission-82-2026.pdf) · [Word](docs/Submission-82-2026.docx) · [Markdown](docs/ARCHITECTURE.md)

| מסך סדרן – אירוע חדש נכנס בזמן אמת | מסך טכנאי – טיפול באירוע |
|---|---|
| ![dispatcher](docs/screenshots/dispatcher-new-event.png) | ![technician](docs/screenshots/technician-event.png) |

---

## מבנה ה-Repository

```
FieldEvents.sln
├── src/
│   ├── FieldEvents.Domain/          ישויות, State Machine, כללי הרשאה (ללא תלויות)
│   ├── FieldEvents.Application/     Use cases, Ports (interfaces), ניתוב התראות
│   ├── FieldEvents.Infrastructure/  EF Core + SQL Server, Migrations, Web Push, Presence
│   ├── FieldEvents.Api/             Minimal APIs, JWT, Agent auth, SignalR Hub
│   ├── FieldEvents.Agent/           Worker Service: Webhooks, Outbox (SQLite), Forwarder
│   └── FieldEvents.Contracts/       חוזה Agent ↔ Server
├── tests/
│   ├── FieldEvents.Domain.Tests/          42 בדיקות: State Machine, הרשאות, היסטוריה
│   ├── FieldEvents.Api.IntegrationTests/  25 בדיקות: Flow מלא, Idempotency, הרשאות, העברה בין טכנאים, Presence, התראות, Web Push
│   └── FieldEvents.Agent.Tests/           8 בדיקות: שרת למטה, Restart, כפילויות, Dead-letter, HTTPS
├── web/                             Angular 20 (Standalone, Signals, Zoneless)
├── db/schema.sql                    סקריפט SQL שנוצר מה-Migration (ל-DBA)
├── scripts/send-event.(sh|ps1)      סימולציה של מקור חיצוני
├── scripts/seed-demo.(sh|mjs)       נתוני דמו: 5 אירועים דרך ה-Agent
├── e2e/full-flow.mjs                בדיקת E2E בדפדפן (Playwright)
├── docker-compose.yml               SQL Server מקומי
└── azure-pipelines.yml              CI/CD ב-Azure DevOps
```

## דרישות מקדימות
* .NET SDK 10
* Node.js 20.19+ / 22 (ל-Angular 20)
* SQL Server (מקומי / Docker / LocalDB). **אופציונלי:** אפשר להריץ דמו על SQLite בלי להתקין כלום (ראו למטה)

## הרצה בענן בלי התקנה (GitHub Codespaces)
Code ← Codespaces ← Create codespace, ואז `bash scripts/run-demo.sh`. הוראות מלאות: [CODESPACES.md](CODESPACES.md)

## הרצה מהירה

### 1. תעודת פיתוח (פעם אחת)
```bash
dotnet dev-certs https --trust
```
בלינוקס צריך גם `export SSL_CERT_DIR="$HOME/.aspnet/dev-certs/trust:/usr/lib/ssl/certs"` בטרמינל של ה-Agent, אחרת ה-Agent לא סומך על תעודת ה-API (האירועים ממתינים בתור עד שזה מתוקן).

### 2. מסד נתונים
**אפשרות א' – SQL Server (ברירת המחדל):**
```bash
docker compose up -d        # או SQL Server קיים: עדכנו ConnectionStrings:FieldEvents
```
ה-API מריץ את ה-Migrations בעלייה. משתמשי הדמו נוצרים רק בסביבות Development ו-Testing, לא ב-Production.

**אפשרות ב' – דמו ללא התקנה (SQLite):**
```bash
# PowerShell
$env:Database__Provider="Sqlite"; $env:ConnectionStrings__FieldEvents="Data Source=fieldevents.db"
# bash
export Database__Provider=Sqlite ConnectionStrings__FieldEvents="Data Source=fieldevents.db"
```

### 3. הרצת הרכיבים (3 טרמינלים)
```bash
dotnet run --project src/FieldEvents.Api      # https://localhost:7100
dotnet run --project src/FieldEvents.Agent    # https://localhost:7200
cd web && npm install && npm start            # http://localhost:4200
```

### 4. הדגמת ה-Flow
1. פתחו http://localhost:4200, היכנסו כ-**dispatcher** (סיסמה `Demo123!`).
2. שלחו אירוע ממקור "חיצוני":
   ```bash
   ./scripts/send-event.sh            # bash
   ./scripts/send-event.ps1           # PowerShell
   ```
3. האירוע מופיע מיד בטבלה + Toast, בלי רענון.
4. בחלון Incognito היכנסו כ-**tech1**: הסדרן רואה אותו "מחובר". הקצו לו את האירוע, והוא יקבל אותו מיד.

**נתוני דמו:** `bash scripts/seed-demo.sh` (עם `run-demo.sh`) שולח 5 אירועים דרך ה-Agent, בדיוק כמו מקור חיצוני, ואז הסדרנית והטכנאים מביאים כל אירוע לסטטוס שלו דרך ה-API הרגיל. אין כתיבה ישירה למסד. הרצה חוזרת בטוחה (כפילויות נחסמות לפי `externalId`).

| אירוע | עדיפות | סטטוס | טכנאי |
|---|---|---|---|
| תקלה במערכת המיזוג | גבוהה | בטיפול | אבי |
| תקלה בחיישן טמפרטורה | רגילה | חדש (ממתין להקצאה) | — |
| תקלה בתקשורת | גבוהה | הוקצה | יוסי |
| תקלה במערכת התאורה | נמוכה | ממתין למידע | רונית |
| דיווח על נזילת מים | גבוהה | חדש | — |

עם פרופיל ה-HTTPS (פורטים 7100/7200): `API_URL=https://localhost:7100 AGENT_URL=https://localhost:7200 NODE_TLS_REJECT_UNAUTHORIZED=0 bash scripts/seed-demo.sh`.

**הדגמת עמידות:** עצרו את ה-API, שלחו אירוע (ה-Agent מחזיר `202`), והריצו `curl -k https://localhost:7200/health` כדי לראות `pending: 1`. הפעילו את ה-API שוב: האירוע נמסר ומופיע אצל הסדרן.

### 5. התראות כשהדפדפן סגור (Web Push) – אופציונלי
```bash
npx web-push generate-vapid-keys
cd src/FieldEvents.Api
dotnet user-secrets set "WebPush:PublicKey"  "<public>"
dotnet user-secrets set "WebPush:PrivateKey" "<private>"
```
במסך, לחצו "🔔 קבל התראות גם כשהדפדפן סגור", סגרו את הדפדפן ושלחו אירוע: תתקבל התראת מערכת, ולחיצה עליה פותחת את מסך האירוע.

**מה נבדק אוטומטית ב-CI ומה לא:**
* **צד השרת** (`WebPushDeliveryTests`): מפתחות VAPID זמניים, רישום מנוי לטכנאי, הקצאה כשהטכנאי לא מחובר. הבקשה לשירות ה-Push נלכדת במקום להישלח, ונבדקת: חתימת VAPID תקפה, וההודעה מתפענחת רק עם מפתחות המנוי ומכילה את הכותרת והקישור לאירוע.
* **הצפנה לפי RFC 8291:** השרת שולח עם הספרייה `Lib.Net.Http.WebPush`, בקידוד `aes128gcm` ובכותרת `Authorization: vapid t=..., k=...`. הבדיקה מפענחת את ההודעה לפי התקן עצמו, ולכן תיכשל אם הקידוד ישתנה.
* **מקרים נוספים בצד השרת:** סדרן שלא מחובר מקבל Push על אירוע חדש עם קישור לאירוע; מנוי שעליו שירות ה-Push עונה `404` או `410` נמחק ולא נשלח אליו שוב.
* **ה-Service Worker** (שלב 8 ב-E2E): הודעת Push מוצגת כהתראה, ולחיצה עליה פותחת את האירוע. ההודעה מוזרקת ל-Service Worker בתוך הדפדפן.
* **לא נבדק:** מסירה בפועל דרך שירות ה-Push (FCM) והצגת התראת מערכת כשהדפדפן סגור לגמרי. את זה אפשר לבדוק רק במחשב אמיתי, לפי השלבים למעלה.

## בדיקות
```bash
dotnet test        # 75 בדיקות: Domain, אינטגרציה (API אמיתי in-memory), אמינות Agent
cd web && npx ng build
```
בדיקות האינטגרציה רצות כברירת מחדל על SQLite. להרצה מול SQL Server (כל מופע של `ApiFactory`, כלומר כל מחלקת בדיקות, יוצר מסד זמני משלו דרך ה-Migrations ומוחק אותו בסיום):
```bash
export FE_TEST_SQLSERVER="Server=localhost,1433;User Id=sa;Password=FieldEvents#2026;TrustServerCertificate=True"
dotnet test tests/FieldEvents.Api.IntegrationTests
```
### בדיקת E2E בדפדפן (Playwright)
מול מערכת רצה (`bash scripts/run-demo.sh`, מסד ריק):
```bash
npm install --no-save playwright && npx playwright install chromium
node e2e/full-flow.mjs
```
התרחיש: כניסת סדרנית ← שליחת 5 אירועי הדמו דרך ה-Agent והופעתם במסך הפתוח בלי רענון ← הסטטוסים מתעדכנים במסך ← הקצאת "דיווח על נזילת מים" לרונית מתוך המסך ← רונית נכנסת ורואה רק את האירועים שלה ← רונית מתחילה טיפול ומסך הסדרנית מתעדכן בעצמו ← קישור לאירוע שנפתח בלי חיבור (כמו לחיצה על התראת Push) מוביל לכניסה ואחריה ישר לאירוע ← ה-Service Worker מציג התראה על הודעת Push ולחיצה עליה פותחת את האירוע. צילום מסך בכל שלב (`screenshots/e2e`). הבדיקה רצה גם ב-GitHub Actions (job `ui-tests`).

צילומי הרצה (בדיקות, מסך סדרן, התאוששות אחרי נפילת ה-API, האירועים ב-SQL Server, Docker) נמצאים ב-`docs/evidence`; צילומי ה-E2E ב-`docs/evidence/e2e`.

## משתמשי דמו
| משתמש | תפקיד | סיסמה |
|---|---|---|
| dispatcher | סדרנית | Demo123! |
| tech1 / tech2 / tech3 | טכנאים | Demo123! |

מקורות מוגדרים ב-Agent (Development): `sensor-gateway` (מפתח `dev-source-key-sensor`), `municipal-crm` (מפתח `dev-source-key-crm`), `simulated-sensor` (מקור Pull לדוגמה, כבוי כברירת מחדל).

> ⚠️ כל המפתחות והסיסמאות ב-`appsettings.Development.json` הם לפיתוח בלבד. בייצור: User Secrets / Environment / Key Vault, ו-OIDC מול ה-IdP הארגוני.

## API עיקרי
| Method | Path | הרשאה |
|---|---|---|
| POST | `/sources/{sourceId}/events` (Agent) | `X-Source-Key`, ‏HTTPS בלבד (HTTP מותר רק ב-Development לדמו) |
| POST | `/api/v1/ingest/events` | Agent (`X-Agent-Id` + `X-Agent-Key`) |
| POST | `/api/auth/login` | Anonymous (דמו) |
| GET | `/api/events`, `/api/events/{id}` | סדרן: הכל / טכנאי: רק שלו |
| POST | `/api/events/{id}/assign` | סדרן |
| POST | `/api/events/{id}/transfer` | סדרן / טכנאי (רק אירוע שלו) |
| POST | `/api/events/{id}/transitions/{trigger}` | לפי State Machine + תפקיד |
| PUT | `/api/events/{id}/priority` | סדרן / טכנאי (שלו) |
| POST | `/api/events/{id}/comments` | סדרן / טכנאי (שלו) |
| POST | `/api/events/{id}/claim-requests` | טכנאי (Stub) |
| GET | `/api/technicians` | סדרן (כולל עומס ומצב חיבור) |
| GET | `/api/technicians/transfer-targets` | משתמש מחובר (יעדי העברה: שם ומצב חיבור, בלי עומס) |
| POST | `/api/push/subscriptions` | משתמש מחובר |
| WS | `/hubs/notifications` | JWT |

---

## שימוש בכלי AI ומקורות עזר

**כלים:** אני עובדת באופן שוטף עם ChatGPT ו-Claude. במטלה השתמשתי ב-Claude (Anthropic) כעוזר פיתוח לכתיבת קוד, בדיקות וטיוטת התיעוד. תיעוד רשמי של Microsoft Learn (ASP.NET Core 10, EF Core 10, SignalR) ו-Angular, MDN (Push API, Service Workers) ו-RFC 8030/8292 (Web Push / VAPID).

**מה נבדק, שונה או נדחה מתוך ההצעות:**
* **Stateless (ספריית State Machine) – נדחה.** 13 מעברים לא מצדיקים תלות. טבלה מפורשת + בדיקה שמוודאת שהטבלה תואמת לתיעוד קריאות יותר ב-Code Review.
* **`rowversion` ל-Concurrency – שונה** ל-`ConcurrencyStamp` (Guid), כי הוא לא נתמך ב-SQLite שבו רצות בדיקות האינטגרציה.
* **שמירת Priority כמחרוזת – תוקן.** המיון בדשבורד היה אלפביתי ושגוי ("Critical" < "High" < "Low" < "Normal"), ולכן Priority נשמר כ-int בעוד Status נשאר מחרוזת.
* **מפתחות GUID שנוצרים ב-Domain:** נוסף `ValueGeneratedNever`. בלעדיו EF מתייחס לרשומות היסטוריה חדשות כ-Modified במקום Added.
* **השוואה לטיוטה מ-ChatGPT:** נוסף Unique על `(SourceId, ExternalId)` בשרת (קו הגנה שני מפני כפילויות, עם בדיקה), ותיעוד של אובדן דיסק ב-Agent, Rotation למפתחות, מדדי ניטור ו-Transactional Outbox בשרת כשלב הבא.
* **Code Review ותיקונים:** כשל בשליפת נמעני התראה החזיר `500` על פעולה שהצליחה (תוקן + בדיקה); Logout לא ביטל את רישום ה-Push של המכשיר (תוקן); חיבור SignalR חוזר אחרי Logout (תוקן); טעינת טכנאים מיותרת אצל טכנאי אחרי Reconnect (תוקן); חיבור SignalR פתוח לא נסגר כשתוקף הטוקן פג (תוקן + בדיקה).
* **סקירה נוספת (ChatGPT), 7 ממצאים, כולם אומתו מול הקוד ותוקנו:** חיבור SignalR לא חזר אחרי ניתוק ארוך (תוקן, נבדק בדפדפן); מסך אירוע המשיך להציג מידע אחרי שהאירוע הועבר לטכנאי אחר (תוקן, נבדק בדפדפן); מסך אירוע לא נטען מחדש אחרי Reconnect (תוקן); `Endpoint` של Push התקבל מכל כתובת HTTPS (רשימה מותרת של שירותי Push + בדיקה); כשל בשליפת שמות אחרי שמירה החזיר שגיאה (תוקן + בדיקה); טכנאי ראה את עומס הטכנאים האחרים (נקודת קצה נפרדת להעברה + בדיקה); Jitter עקף את תקרת ה-Retry של ה-Agent (תוקן + בדיקה).
* **בדיקה חיצונית על הצפנת Push:** הספרייה הקודמת (`WebPush` 1.0.13) שלחה בקידוד `aesgcm` הישן, במקום `aes128gcm` שמוגדר ב-RFC 8291. הוחלפה ב-`Lib.Net.Http.WebPush` 3.3.1, והבדיקות עודכנו לפענח לפי RFC 8291. נוספו בדיקות ל-Push לסדרן לא מחובר, למחיקת מנוי שפג, ולמשתמש עם שתי לשוניות (נשאר מחובר עד שהלשונית האחרונה נסגרת).
* **סקירה שלישית (ChatGPT), 4 ממצאים + תיקון README, כולם אומתו מול הקוד ותוקנו:** משתמשי דמו נוצרו גם ב-Production (מוגבל ל-Development/Testing + בדיקה); לחיצה על התראת Push בלי חיבור הובילה אחרי הכניסה לדשבורד ולא לאירוע (`returnUrl` שמוגבל לאזור של התפקיד, נבדק ב-E2E); ביטול, הסרת הקצאה, סגירה או שינוי עדיפות ע"י הסדרן לא עדכנו את הטכנאי (עדכון בזמן אמת לטכנאי + בדיקה); ה-Agent קיבל אירועים גם ב-HTTP (נדחה מחוץ ל-Development + בדיקה); הרשאת `/api/technicians` ב-README תוקנה.
* **חבילת `Microsoft.AspNetCore.SignalR.Core 1.2.0` – נדחתה** (ישנה). הוחלפה ב-`FrameworkReference` ל-ASP.NET Core.
* **אזהרות פגיעות ידועות** (SQLitePCLRaw, System.Security.Cryptography.Pkcs) **טופלו** במעבר ל-Central Package Management ועדכון גרסאות.
* **RabbitMQ בין ה-Agent לשרת – נדחה** לטובת REST + Outbox (נימוק בסעיף 3.3 במסמך הארכיטקטורה). **MediatR – נדחה** (מעט Use cases, רישיון מסחרי בגרסאות חדשות).
* **SQLite לא תומך ב-`ORDER BY DateTimeOffset`** – התגלה בבדיקות אינטגרציה ותוקן בהמרה לספק SQLite בלבד.
* **הרצה מלאה מול SQL Server 2022 (Docker):** ה-Migrations, כל הבדיקות, וה-Flow בדפדפן (Playwright): מקור → Agent → שרת → מסך הסדרן בלי רענון, כולל כפילות (`duplicate`), מפתח שגוי (`401`) וקליטה אחרי שה-API חזר לפעול. צילומים ב-`docs/evidence`.

