# Field Event Management System

מערכת לניהול אירועי שטח בזמן אמת: **Agent** שקולט אירועים ממקורות שונים, **שרת מרכזי** (ASP.NET Core 10) שמנהל את הלוגיקה, ה-State Machine וההרשאות, ו-**ממשק Angular 20** נפרד לסדרן ולטכנאי, עם עדכונים בזמן אמת (SignalR) והתראות גם כשהדפדפן סגור (Web Push).

📐 **מסמך ארכיטקטורה מלא, כולל נימוקים ו-Trade-offs:** [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)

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
│   ├── FieldEvents.Api.IntegrationTests/  13 בדיקות: Flow מלא, Idempotency, הרשאות, Presence, התראות
│   └── FieldEvents.Agent.Tests/           6 בדיקות: שרת למטה, Restart, כפילויות, Dead-letter
├── web/                             Angular 20 (Standalone, Signals, Zoneless)
├── db/schema.sql                    סקריפט SQL שנוצר מה-Migration (ל-DBA)
├── scripts/send-event.(sh|ps1)      סימולציה של מקור חיצוני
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

### 2. מסד נתונים
**אפשרות א' – SQL Server (ברירת המחדל):**
```bash
docker compose up -d        # או SQL Server קיים: עדכנו ConnectionStrings:FieldEvents
```
ה-API מריץ את ה-Migrations וזורע משתמשי דמו בעלייה.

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

**הדגמת עמידות:** עצרו את ה-API, שלחו אירוע (ה-Agent מחזיר `202`), והריצו `curl -k https://localhost:7200/health` כדי לראות `pending: 1`. הפעילו את ה-API שוב: האירוע נמסר ומופיע אצל הסדרן.

### 5. התראות כשהדפדפן סגור (Web Push) – אופציונלי
```bash
npx web-push generate-vapid-keys
cd src/FieldEvents.Api
dotnet user-secrets set "WebPush:PublicKey"  "<public>"
dotnet user-secrets set "WebPush:PrivateKey" "<private>"
```
במסך, לחצו "🔔 קבל התראות גם כשהדפדפן סגור", סגרו את הדפדפן ושלחו אירוע: תתקבל התראת מערכת, ולחיצה עליה פותחת את מסך האירוע.

## בדיקות
```bash
dotnet test        # 61 בדיקות: Domain, אינטגרציה (API אמיתי in-memory), אמינות Agent
cd web && npx ng build
```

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
| POST | `/sources/{sourceId}/events` (Agent) | `X-Source-Key` |
| POST | `/api/v1/ingest/events` | Agent (`X-Agent-Id` + `X-Agent-Key`) |
| POST | `/api/auth/login` | Anonymous (דמו) |
| GET | `/api/events`, `/api/events/{id}` | סדרן: הכל / טכנאי: רק שלו |
| POST | `/api/events/{id}/assign` | סדרן |
| POST | `/api/events/{id}/transfer` | סדרן / טכנאי (רק אירוע שלו) |
| POST | `/api/events/{id}/transitions/{trigger}` | לפי State Machine + תפקיד |
| PUT | `/api/events/{id}/priority` | סדרן / טכנאי (שלו) |
| POST | `/api/events/{id}/comments` | סדרן / טכנאי (שלו) |
| POST | `/api/events/{id}/claim-requests` | טכנאי (Stub) |
| GET | `/api/technicians` | משתמש מחובר |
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
* **Code Review ותיקונים:** כשל בשליפת נמעני התראה החזיר `500` על פעולה שהצליחה (תוקן + בדיקה); Logout לא ביטל את רישום ה-Push של המכשיר (תוקן); חיבור SignalR חוזר אחרי Logout (תוקן); טעינת טכנאים מיותרת אצל טכנאי אחרי Reconnect (תוקן).
* **חבילת `Microsoft.AspNetCore.SignalR.Core 1.2.0` – נדחתה** (ישנה). הוחלפה ב-`FrameworkReference` ל-ASP.NET Core.
* **אזהרות פגיעות ידועות** (SQLitePCLRaw, System.Security.Cryptography.Pkcs) **טופלו** במעבר ל-Central Package Management ועדכון גרסאות.
* **RabbitMQ בין ה-Agent לשרת – נדחה** לטובת REST + Outbox (נימוק בסעיף 3.5 במסמך הארכיטקטורה). **MediatR – נדחה** (מעט Use cases, רישיון מסחרי בגרסאות חדשות).
* **SQLite לא תומך ב-`ORDER BY DateTimeOffset`** – התגלה בבדיקות אינטגרציה ותוקן בהמרה לספק SQLite בלבד.
* כל ה-Flow הורץ בפועל בדפדפן (Playwright): מקור → Agent → שרת → סדרן ב-~83ms, כולל כפילות (`200 duplicate`) ומפתח שגוי (`401`). במהלך ההרצה, תקלת TLS בין ה-Agent לשרת הדגימה בפועל שה-Outbox שומר את האירוע ומוסר אותו אחרי Restart.

<!-- TODO (מוריה): לפני ההגשה, עברי על הרשימה, מחקי מה שלא בדקת בעצמך והוסיפי שינויים שעשית. -->
