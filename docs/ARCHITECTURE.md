# מסמך ארכיטקטורה – Field Event Management System

> מערכת מרכזית לניהול אירועי שטח בזמן אמת: מרגע כניסת האירוע ממקור חיצוני ועד לסגירתו, עם תקשורת רציפה בין הסדרן לטכנאי.
>
> טכנולוגיות: **.NET 10 (ASP.NET Core, EF Core 10), Angular 20, SQL Server, SignalR, Web Push**.

## תוכן עניינים
1. [תרשים ארכיטקטורה](#1-תרשים-ארכיטקטורה)
2. [רכיבי המערכת ותפקידם](#2-רכיבי-המערכת-ותפקידם)
3. [ה-Agent – קליטת אירועים ותקשורת עם השרת](#3-ה-agent--קליטת-אירועים-ותקשורת-עם-השרת)
4. [State Machine של אירוע](#4-state-machine-של-אירוע)
5. [מודל נתונים](#5-מודל-נתונים)
6. [אבטחה ואימות](#6-אבטחה-ואימות)
7. [התנהגות כאשר רכיב אינו זמין](#7-התנהגות-כאשר-רכיב-אינו-זמין)
8. [תקשורת בזמן אמת והתראות – שני מצבים](#8-תקשורת-בזמן-אמת-והתראות--שני-מצבים)
9. [Trade-offs ובחירות טכנולוגיות מנומקות](#9-trade-offs-ובחירות-טכנולוגיות-מנומקות)
10. [מה מומש ומה נשאר ברמת Skeleton](#10-מה-מומש-ומה-נשאר-ברמת-skeleton)
11. [שאלת בונוס – תמיכה במצב Offline](#11-שאלת-בונוס--תמיכה-במצב-offline)
12. [פריסה, DevOps ותחזוקה בייצור](#12-פריסה-devops-ותחזוקה-בייצור)

---

## 1. תרשים ארכיטקטורה

```mermaid
flowchart LR
    subgraph Sources["מקורות חיצוניים"]
        S1["חיישנים / Gateway<br/>(Webhook)"]
        S2["מערכת חיצונית<br/>(Webhook)"]
        S3["מקור Pull<br/>(Polling / MQTT – IEventSource)"]
    end

    subgraph AgentHost["Agent (.NET 10 Worker + Kestrel)"]
        WH["Webhook Endpoint<br/>POST /sources/{id}/events<br/>אימות X-Source-Key"]
        SR["SourceRegistry<br/>(מקורות Pull)"]
        IN["EventIntake<br/>ולידציה + נרמול"]
        OB[("Outbox<br/>SQLite – WAL")]
        FW["OutboxForwarder<br/>Retry + Backoff + Dead-letter"]
        WH --> IN
        SR --> IN
        IN --> OB
        OB --> FW
    end

    subgraph Server["שרת מרכזי (ASP.NET Core 10)"]
        API["REST API<br/>Minimal APIs"]
        ING["IngestEventHandler<br/>Idempotency"]
        DOM["Domain<br/>FieldEvent + State Machine"]
        NS["NotificationService<br/>ניתוב ערוצים"]
        HUB["SignalR Hub<br/>+ Presence"]
        WP["WebPushNotifier<br/>(VAPID)"]
        API --> ING --> DOM
        API --> DOM
        ING --> NS
        NS --> HUB
        NS --> WP
    end

    DB[("SQL Server")]
    PS["Push Service של הדפדפן<br/>(FCM / Mozilla / Apple)"]

    subgraph Clients["Angular 20 (Desktop / Tablet / Mobile)"]
        D["ממשק סדרן"]
        T["ממשק טכנאי"]
        SW["Service Worker<br/>push-sw.js"]
    end

    S1 & S2 -- HTTPS --> WH
    S3 -. pull .-> SR
    FW -- "HTTPS POST /api/v1/ingest/events<br/>X-Agent-Id / X-Agent-Key" --> API
    DOM <--> DB
    HUB -- "WSS (משתמש מחובר)" --> D & T
    D & T -- "HTTPS REST + JWT" --> API
    WP -- "Web Push (מוצפן)" --> PS --> SW
```

**ה-Flow שמומש מקצה לקצה (בצבע הנתיב העיקרי):**

```mermaid
sequenceDiagram
    autonumber
    participant Src as מקור חיצוני
    participant Ag as Agent
    participant Ob as Outbox (SQLite)
    participant Api as שרת מרכזי
    participant Db as SQL Server
    participant Hub as SignalR / Web Push
    participant Disp as סדרן (Angular)

    Src->>Ag: POST /sources/sensor-gateway/events (X-Source-Key)
    Ag->>Ag: אימות מקור + ולידציה
    Ag->>Ob: INSERT (IngestionId חדש, dedup לפי SourceId+ExternalId)
    Ag-->>Src: 202 Accepted {ingestionId}
    Ob->>Api: POST /api/v1/ingest/events (X-Agent-Key)
    Api->>Db: האם IngestionId קיים? אם לא – INSERT Event + History
    Api-->>Ob: 201 Created (או 200 Duplicate)
    Ob->>Ob: Status = Delivered
    Api->>Hub: NotifyDispatchers(EventCreated)
    alt הסדרן מחובר
        Hub->>Disp: SignalR "notification" (מתעדכן מיידית ב-UI)
    else הדפדפן סגור
        Hub->>Disp: Web Push → Service Worker → התראת מערכת הפעלה
    end
```

בהרצה מקומית נמדד זמן של כ-**83ms** מרגע שליחת ה-Webhook ל-Agent ועד שהאירוע הופיע במסך הסדרן (צילום מסך: `docs/screenshots/dispatcher-new-event.png`).

---

## 2. רכיבי המערכת ותפקידם

| רכיב | פרויקט | אחריות | **לא** באחריותו |
|---|---|---|---|
| **Agent** | `FieldEvents.Agent` | חשיפה למקורות, אימות מקורות, ולידציה ונרמול, שמירה עמידה (Outbox), העברה אמינה לשרת | לוגיקה עסקית, הרשאות משתמשים, החלטה למי להודיע |
| **Contracts** | `FieldEvents.Contracts` | חוזה ה-Wire בין Agent לשרת (`IngestEventRequest`) – assembly קטן ששני הצדדים מקמפלים מולו | – |
| **Domain** | `FieldEvents.Domain` | ישויות (`FieldEvent`, `AppUser`...), State Machine, כללי הרשאה לפי תפקיד ובעלות. ללא תלות בתשתית | I/O, DB, HTTP |
| **Application** | `FieldEvents.Application` | Use Cases (קליטה, הקצאה, העברה, שאילתות), ממשקי Ports (Repositories, Notifiers, Presence), מדיניות ניתוב התראות | פרטי EF/SignalR/WebPush |
| **Infrastructure** | `FieldEvents.Infrastructure` | EF Core + SQL Server, Repositories, Migrations, Web Push, Presence tracker | כללים עסקיים |
| **Api** | `FieldEvents.Api` | Composition root, Endpoints, אימות (JWT + Agent key), Authorization policies, SignalR Hub, מיפוי שגיאות ל-ProblemDetails | כללים עסקיים |
| **Web** | `web/` (Angular 20) | ממשק נפרד לסדרן ולטכנאי, SignalR client, Service Worker ל-Push | אכיפת הרשאות (רק הסתרת כפתורים – האכיפה בשרת) |

**כיוון התלויות** (Clean Architecture): `Api → Infrastructure → Application → Domain`. ה-Domain לא מכיר אף אחד, ולכן ה-State Machine נבדק בבדיקות יחידה טהורות ללא Mock-ים.

---

## 3. ה-Agent – קליטת אירועים ותקשורת עם השרת

### 3.1 צורת המימוש שנבחרה
**.NET 10 Worker Service עם Kestrel מובנה** – תהליך אחד שמריץ:
* **Kestrel** – endpoint ‏HTTPS לקבלת אירועים ממקורות מסוג Push (Webhooks).
* **`SourceRegistry`** (BackgroundService) – מריץ לולאה מבודדת לכל מקור מסוג Pull (`IEventSource`). מקור שקורס מופעל מחדש אחרי השהיה, ואינו משפיע על מקורות אחרים.
* **`OutboxForwarder`** (BackgroundService) – מרוקן את ה-Outbox לשרת.

אותו Binary רץ כ-**Windows Service** (`UseWindowsService`), כ-**systemd unit** (`UseSystemd`) או כ-**Container**, בלי שינוי קוד.

### 3.2 חלופות שנשקלו למימוש ה-Agent

| חלופה | יתרונות | חסרונות | החלטה |
|---|---|---|---|
| **‏.NET Worker Service + Kestrel** | אותה שפה וכלים כמו השרת (צוות אחד, Code Review אחיד, שיתוף `Contracts`), ביצועים גבוהים, תמיכה מובנית ב-Windows Service/systemd, DI/Logging/Config זהים לשרת | Footprint גדול מעט יותר מסקריפט | **נבחר** |
| **Python (FastAPI + asyncio)** | מהיר לכתיבה, ספריות רבות ל-IoT/MQTT | Stack נוסף לתחזוקה ולאבטחה, אין שיתוף חוזים מקומפל, פריסה כ-Service בווינדוס פחות טבעית בסביבה מיקרוסופטית | נדחה – מוסיף מורכבות תפעולית בלי יתרון מהותי לנפח קטן של הודעות קצרות |
| **Azure Functions / Serverless** | סקיילינג אוטומטי, ללא ניהול שרתים | תלות בענן (לא תמיד אפשרי במשרד ממשלתי / רשת סגורה), Cold start, קשה להריץ ליד חיישנים ברשת מקומית | נדחה |
| **לשלב את ה-Agent בתוך השרת המרכזי** | פחות רכיבים | אין בידוד: עומס/תקלה במקור פוגע בשרת; אי אפשר להציב Agent ברשת קרובה למקורות (DMZ / אתר מרוחק) | נדחה – ההפרדה היא דרישה וגם יתרון אבטחתי |

### 3.3 כיצד נחשף ה-Agent לעולם החיצוני
* **מקורות Push** (רוב המקרים): `POST https://agent-host/sources/{sourceId}/events` עם Header ‏`X-Source-Key`.
  * תשובות: `202 Accepted` = נשמר בדיסק ויימסר; `200` = כפילות (אותו `ExternalId` כבר התקבל); `400` = לא תקין; `401` = מקור/מפתח לא מוכר; `429` = חריגה מ-Rate limit של המקור.
* **מקורות Pull**: מחלקה שמממשת `IEventSource` (דוגמה: `SimulatedSensorSource`), שמתשאלת מערכת חיצונית או מאזינה ל-MQTT/Serial.
* פורמט קנוני אחד (`SourceEventPayload`). מקור בפורמט שונה מקבל Adapter קטן, ושאר ה-Pipeline משותף.

### 3.4 כיצד מחברים מקור חדש בקלות
* **מקור Webhook – אפס קוד:** מוסיפים רשומה לקונפיגורציה:
  ```json
  { "Id": "municipal-crm", "Type": "Webhook", "Enabled": true, "ApiKeyHash": "<SHA-256 של המפתח>" }
  ```
  ומעבירים למקור את המפתח עצמו בערוץ מאובטח. בשרת המרכזי לא משנים דבר.
* **החלפת מפתח (Rotation) בלי השבתה:** בייצור כל מקור יחזיק שני Hash פעילים בתקופת המעבר (ישן וחדש). מוסיפים את החדש, מעדכנים את המקור, ואז מוחקים את הישן. כשמספר המקורות גדל, ההגדרה עוברת מקובץ קונפיגורציה לטבלת `Sources` עם ממשק ניהול.
* **מקור Pull – מחלקה אחת:** מממשים `IEventSource` ורושמים ב-DI (`AddSingleton<IEventSource, MySource>()`). האימות, ה-Outbox, ה-Retry והניטור נשארים כמו שהם (עקרון Open/Closed).

### 3.5 מנגנון התקשורת בין ה-Agent לשרת – והנימוק
**נבחר: HTTPS REST (`POST /api/v1/ingest/events`) + Outbox מקומי עמיד + Idempotency Key.**

| חלופה | יתרונות | חסרונות |
|---|---|---|
| **REST/HTTPS + Outbox (נבחר)** | פשוט, עובר כל Firewall/Proxy ארגוני, קל לניטור ולדיבוג (curl), השרת כבר ASP.NET Core, סטטוס HTTP מבחין בין שגיאה זמנית לקבועה | Request לכל אירוע (זניח בנפח הנתון: הודעות קטנות) |
| **Message Broker** ‏(RabbitMQ / Azure Service Bus / Kafka) | Decoupling מלא, Buffer מרכזי, Fan-out | רכיב תשתית נוסף להתקנה, אבטחה, HA וגיבוי. ה-Agent עדיין צריך Buffer מקומי למקרה שה-Broker לא זמין. Overkill לנפח קטן |
| **gRPC (Streaming)** | יעיל, חוזה חזק | פחות ידידותי ל-Proxy ארגוני ול-Load balancer, קשה יותר לדיבוג, אין יתרון ממשי בהודעות קטנות ונדירות יחסית |
| **SignalR מה-Agent לשרת** | כבר קיים בשרת | מיועד ל-Push לשרת→לקוח. אין אישור מסירה מובנה ברמת ההודעה, ומערבב ערוצי Agent ו-UI |

**הנימוק:** הדרישה המרכזית היא **"אירוע לא נאבד"**, לא Throughput. את זה משיגים ב-Outbox מקומי ובאידמפוטנטיות, וכך הערוץ עצמו יכול להיות הפשוט והאמין ביותר. אם בעתיד יגדל הנפח או יידרשו כמה צרכנים (BI, מערכות נוספות), מחליפים את `CentralServerClient` בשולח ל-Broker, וה-Outbox וה-Intake נשארים.

### 3.6 גבולות אחריות Agent ↔ שרת
* **ה-Agent אחראי על:** "מי המקור ואם הוא אמיתי" (אימות מקור), תקינות מבנית, מניעת כפילויות מאותו מקור, ושמירה עד מסירה.
* **השרת אחראי על:** "מי ה-Agent" (אימות Agent), Idempotency סופית, כל הלוגיקה העסקית, הרשאות משתמשים, היסטוריה והתראות.
* **השרת לא מכיר את מפתחות המקורות.** הוא סומך על Agent מאומת שמעיד על `SourceId`. כך החלפת מפתח של מקור לא נוגעת בשרת, ו-Agent שנפרץ מוגבל למה שה-Agent עצמו מורשה.

### 3.7 אמינות – At-least-once + Idempotency = Effectively-once
1. ה-Agent מחזיר `202` למקור **רק אחרי** שהשורה נכתבה לדיסק (SQLite ב-`WAL` + `synchronous=FULL`).
2. לכל אירוע נוצר `IngestionId` (‏GUID v7) **פעם אחת**, בזמן הקליטה, ונשלח בכל ניסיון חוזר.
3. השרת בודק אם ה-`IngestionId` קיים. קיים: מחזיר `200 Duplicate` עם אותו `EventId`. בנוסף יש **Unique Index** על `IngestionId` שמגן מפני Race בין שני ניסיונות מקבילים (חריגת Unique → מטופלת כ-Duplicate).
   **קו הגנה שני בשרת:** Unique Index מסונן על `(SourceId, ExternalId)`. אם אותו אירוע מגיע עם `IngestionId` חדש (למשל דיסק ה-Agent אבד והמקור שלח שוב, או שני Agents קיבלו אותו אירוע), השרת מזהה אותו כאותו אירוע ולא יוצר כפילות (בדיקה `Same_source_event_with_new_ingestion_id_is_not_duplicated`). ה-`SourceId` נקבע לפי המקור **שאומת**, ולא לפי שדה שהמקור כותב בגוף ההודעה.
4. סיווג תשובות: `2xx` = נמסר; `400/422` = **Dead-letter** (לא חוסם את התור, נשמר לבדיקה ידנית); רשת/`5xx`/`401`/`429` = **Retry** עם Exponential Backoff + Jitter, עד תקרה של 5 דקות.
5. `AddStandardResilienceHandler` מטפל בתקלות רגעיות (Timeout, Circuit breaker), וה-Outbox מטפל בהשבתות ארוכות.
6. `GET /health` של ה-Agent מחזיר עומק תור, Dead-letter וגיל ההודעה הממתינה הוותיקה ביותר, כבסיס להתראות ניטור.
7. **ה-Agent לעולם לא מאשר מה שלא נשמר:** אם הכתיבה לדיסק נכשלה, המקור מקבל שגיאה (`5xx`) ולא `202`, ולכן הוא ינסה שוב. בייצור יוגדר גם גבול לגודל התור: בהגעה אליו ה-Agent יחזיר `503` עם `Retry-After` במקום למלא את הדיסק.

---

## 4. State Machine של אירוע

### 4.1 מצבים
| מצב | משמעות |
|---|---|
| `New` | **מצב ראשוני** – נקלט ממקור, טרם הוקצה |
| `Assigned` | **מוקצה** לטכנאי, טרם התחיל טיפול |
| `InProgress` | **ביניים** – בטיפול פעיל |
| `WaitingForInfo` | **ביניים** – הטיפול מושהה עד קבלת מידע |
| `Completed` | **סופי** – הושלם |
| `Cancelled` | **סופי** – בוטל (התראת שווא, כפילות...) |

### 4.2 תרשים מעברים

```mermaid
stateDiagram-v2
    [*] --> New : נקלט ממקור (מערכת)
    New --> Assigned : Assign (סדרן)
    New --> Cancelled : Cancel (סדרן)

    Assigned --> InProgress : StartWork (טכנאי)
    Assigned --> Assigned : Transfer (סדרן / טכנאי)
    Assigned --> New : Unassign (סדרן)
    Assigned --> Cancelled : Cancel (סדרן)

    InProgress --> WaitingForInfo : RequestInfo (טכנאי)
    InProgress --> Completed : Complete (טכנאי)
    InProgress --> Assigned : Transfer (סדרן / טכנאי)
    InProgress --> Cancelled : Cancel (סדרן)

    WaitingForInfo --> InProgress : ResumeWork (סדרן / טכנאי)
    WaitingForInfo --> Assigned : Transfer (סדרן / טכנאי)
    WaitingForInfo --> Cancelled : Cancel (סדרן)

    Completed --> [*]
    Cancelled --> [*]
```

### 4.3 החלטות תכנון
* **מבוסס Triggers, לא "קבע סטטוס X".** ל-API אין `PUT status`. כל מעבר הוא פעולה עסקית עם משמעות (`StartWork`, `Complete`...), וכך אי אפשר "לקפוץ" ל-`Completed` מ-`New`.
* **טבלת מעברים אחת (`EventStateMachine`) היא מקור האמת.** כל מה שלא מופיע בה אסור (Deny by default). היא `FrozenDictionary` טהורה: בלי I/O, בלי זמן, בלי משתמשים.
* **שלוש שכבות בדיקה בכל מעבר** (בתוך `FieldEvent.Fire`):
  1. **תפקיד** – `EventPermissions`: האם התפקיד רשאי לבצע את ה-Trigger (טכנאי לא מבטל, סדרן לא "מתחיל טיפול").
  2. **בעלות** – טכנאי פועל רק על אירוע שמוקצה לו.
  3. **מצב** – האם המעבר חוקי מהמצב הנוכחי.
* **Transfer מחזיר ל-`Assigned`**: הטכנאי החדש צריך לאשר התחלת טיפול, וכך ברור מתי הוא באמת לקח אחריות.
* **היסטוריה:** כל מעבר מוסיף רשומה בלתי ניתנת לשינוי ל-`EventStatusHistory` (From, To, Trigger, משתמש, חותמת זמן UTC, טכנאי מוקצה, הערה). הרשומה נוצרת **בתוך** ה-Aggregate, באותה טרנזקציה עם שינוי הסטטוס, כך שאי אפשר לשנות סטטוס בלי תיעוד.
* **Concurrency:** `ConcurrencyStamp` מתחדש בכל שינוי. שני סדרנים שמקצים במקביל: השני מקבל `409 Conflict` ולא דורס.
* **ספרייה חיצונית (Stateless) נשקלה ונדחתה**: 13 מעברים לא מצדיקים תלות. טבלה מפורשת קריאה יותר ב-Code Review, ובדיקה אחת מוודאת שהטבלה תואמת בדיוק למה שמתועד.

### 4.4 בדיקות (`tests/FieldEvents.Domain.Tests` – ‏42 בדיקות)
* כל מעבר חוקי מחזיר את המצב הצפוי (Theory).
* **כל צירוף (מצב × Trigger) שלא בטבלה נזרק** (`InvalidStateTransitionException`).
* הטבלה בקוד = הטבלה המתועדת (מונע הוספת מעבר "בשקט").
* מצבים סופיים ללא יציאות; מכל מצב לא-סופי יש מסלול למצב סופי (BFS).
* הרשאות תפקיד, בעלות, העברה בין טכנאים, היסטוריה עם משתמש וזמן, ומעבר לא חוקי שלא משנה מצב ולא מוסיף היסטוריה.

---

## 5. מודל נתונים

```mermaid
erDiagram
    Users ||--o{ Events : "AssignedTechnicianId"
    Users ||--o{ EventStatusHistory : "ChangedByUserId"
    Users ||--o{ EventComments : "AuthorUserId"
    Users ||--o{ PushSubscriptions : "UserId"
    Events ||--o{ EventStatusHistory : "EventId"
    Events ||--o{ EventComments : "EventId"

    Users {
        uniqueidentifier Id PK
        nvarchar UserName UK
        nvarchar DisplayName
        nvarchar Role "Dispatcher | Technician"
        bit IsActive
        nvarchar PasswordHash "demo only"
    }
    Events {
        uniqueidentifier Id PK
        uniqueidentifier IngestionId UK "idempotency"
        nvarchar SourceId
        nvarchar ExternalId
        nvarchar Title
        nvarchar Description
        float Latitude
        float Longitude
        int Priority
        nvarchar Status
        uniqueidentifier AssignedTechnicianId FK
        datetimeoffset OccurredAt
        datetimeoffset CreatedAt
        datetimeoffset UpdatedAt
        uniqueidentifier ConcurrencyStamp
    }
    EventStatusHistory {
        uniqueidentifier Id PK
        uniqueidentifier EventId FK
        nvarchar FromStatus
        nvarchar ToStatus
        nvarchar Trigger
        uniqueidentifier ChangedByUserId FK "NULL = system"
        datetimeoffset ChangedAt
        uniqueidentifier AssignedTechnicianId
        nvarchar Note
    }
    EventComments {
        uniqueidentifier Id PK
        uniqueidentifier EventId FK
        uniqueidentifier AuthorUserId FK
        nvarchar Text
        datetimeoffset CreatedAt
    }
    PushSubscriptions {
        uniqueidentifier Id PK
        uniqueidentifier UserId FK
        nvarchar Endpoint UK
        nvarchar P256dh
        nvarchar Auth
        datetimeoffset CreatedAt
    }
```

**אינדקסים:** `UX_Events_IngestionId` (אידמפוטנטיות), `IX_Events_Status` (כל האירועים הפעילים), `IX_Events_AssignedTechnicianId_Status` ("האירועים שלי"), `IX_EventStatusHistory_EventId_ChangedAt`, `UX_PushSubscriptions_Endpoint`.

**החלטות:**
* `Status`/`Trigger`/`Role` נשמרים **כמחרוזת**: קריא ל-DBA ול-BI, ושינוי סדר ב-enum לא משבש נתונים. **`Priority` נשמר כ-int** כי ממיינים לפיו (כמחרוזת, "Critical" < "High" < "Low" < "Normal" ממוין אלפביתית, כלומר שגוי).
* `datetimeoffset` ב-UTC לכל חותמות הזמן.
* ההיסטוריה היא **Append-only** (אין Update/Delete בקוד).
* ה-Schema מנוהל ב-**EF Core Migrations** (`src/FieldEvents.Infrastructure/Persistence/Migrations`). סקריפט SQL מוכן ל-DBA נמצא ב-`db/schema.sql`.
* **מקום לשיפור בייצור:** מפתח GUID אקראי כ-Clustered Index גורם לפיצול דפים. בנפח גבוה הייתי עובר ל-`NEWSEQUENTIALID()` או ל-`bigint IDENTITY` כ-Clustered, עם GUID כמזהה חיצוני. בנפח הנוכחי (אירועים בודדים לדקה) ההשפעה זניחה.
* **GIS:** מיקום נשמר כ-Lat/Lon. אם יידרשו שאילתות מרחביות ("אירועים ברדיוס 2 ק"מ", "הטכנאי הקרוב") נעבור לעמודת `geography` עם Spatial Index (NetTopologySuite ב-EF Core).

---

## 6. אבטחה ואימות

| ערוץ | מנגנון | נימוק |
|---|---|---|
| מקור → Agent | מפתח API ייחודי לכל מקור (`X-Source-Key`). נשמר רק **SHA-256** שלו, והשוואה ב-`FixedTimeEquals` | ביטול מפתח של מקור בודד בלי לגעת באחרים. Hash = דליפת קונפיגורציה לא חושפת מפתחות. Constant-time = הגנה מ-Timing attack |
| Agent → שרת | Scheme נפרד `AgentApiKey` ‏(`X-Agent-Id` + `X-Agent-Key`, Hash בשרת) ו-Policy ‏`Agent` | **הפרדה מוחלטת** בין זהות מכונה לזהות משתמש: מפתח Agent לא יכול לקרוא אירועים, וטוקן משתמש לא יכול להזריק אירועים (מכוסה בבדיקות) |
| משתמש → שרת | **JWT Bearer** (חתום, תוקף 60 דק'), Claims: `sub`, `role` | Stateless, עובד גם ל-SignalR, תואם IdP ארגוני |
| SignalR | אותו JWT. ל-WebSocket נשלח ב-`access_token` ומתקבל **רק** בנתיב ה-Hub | הדפדפן לא יכול לשלוח Header ב-WebSocket |
| Push | VAPID (RFC 8292). ה-Payload מוצפן מקצה לקצה עם מפתחות ה-Subscription | ספק ה-Push (Google/Mozilla) לא יכול לקרוא את התוכן |

**הפרדת הרשאות – נאכפת בשרת בשלוש שכבות** (ה-UI רק מסתיר כפתורים):
1. **Policy ל-Endpoint:** `Dispatcher` / `Technician` / `AnyUser` / `Agent`.
2. **Data scoping בשאילתות:** טכנאי מקבל רק אירועים שלו. בקשה לאירוע של אחר מחזירה `404` ולא `403`, כדי לא לחשוף שהאירוע קיים.
3. **Domain:** תפקיד + בעלות + מצב בכל מעבר.

**הצפנת תקשורת על כל הערוצים:** HTTPS בכל ה-Endpoints (‏`UseHttpsRedirection` + ‏HSTS בייצור), WSS ל-SignalR, ‏TLS ל-SQL Server (`Encrypt=True`), Web Push מוצפן. ה-Agent מסרב לעלות עם `ServerBaseUrl` שאינו HTTPS (חוץ מ-localhost).

**נוסף:** Rate limiting על Login ועל כל מקור ב-Agent; ‏ProblemDetails בלי Stack trace ללקוח; סודות (Signing key, מפתחות, VAPID private key, Connection string) מגיעים מ-User Secrets / משתני סביבה / Key Vault, ולא מה-Repository (בקונפיגורציית Development יש ערכי Dev בלבד).

**בחירת מנגנון אימות משתמשים:**
* **בדמו:** Login מקומי (`PasswordHasher` של ASP.NET Identity) שמנפיק JWT, כדי שהמערכת תרוץ בלי תלות חיצונית.
* **בייצור (ההמלצה):** **OIDC מול ה-IdP הארגוני** (Entra ID / ADFS), ‏Authorization Code + PKCE ב-Angular, והתפקיד מגיע מ-Group/App Role. ה-API רק **מאמת** טוקנים, ולכן המעבר הוא החלפת קונפיגורציה ב-`AddJwtBearer` (Authority במקום מפתח סימטרי) ומחיקת `AuthEndpoints`/`TokenService`. שאר הקוד לא משתנה.
* **חלופות שנדחו:** Cookie session (פחות נוח ל-SignalR מ-Mobile ולסקיילינג), ASP.NET Identity מלא עם ניהול סיסמאות (במשרד ממשלתי זהויות מנוהלות ב-IdP מרכזי).
* **הקשחת Agent בייצור:** mTLS (תעודת לקוח לכל Agent) או OAuth2 Client Credentials. ה-Scheme וה-Policy נשארים, ורק ה-Handler מוחלף.

---

## 7. התנהגות כאשר רכיב אינו זמין

| רכיב לא זמין | התנהגות | אובדן מידע? |
|---|---|---|
| **שרת מרכזי** | ה-Agent ממשיך לקבל אירועים ולשמור ב-Outbox. Retry עם Backoff עד תקרה של 5 דק'. בחזרת השרת התור מתרוקן, ו-Idempotency מונע כפילויות. **נבדק בפועל:** אירוע ששהה ב-Outbox כשה-Agent לא הצליח להתחבר לשרת, ונמסר אחרי Restart של ה-Agent (ניסיון 3) | לא |
| **Agent** (נפל / Restart) | אירועים שכבר אושרו ב-`202` נמצאים בדיסק ונשלחים בעלייה (בדיקה `Event_survives_agent_restart`). מקור שלא קיבל `202` אחראי לנסות שוב, ו-dedup לפי `ExternalId` מונע כפילות. לזמינות גבוהה: שני Agents מאחורי LB, כל אחד עם Outbox משלו | לא (לאירועים שאושרו) |
| **SQL Server** | ‏`EnableRetryOnFailure` לתקלות רגעיות. אם ה-DB למטה, ה-API מחזיר `5xx` לקליטה, וה-Agent שומר ומנסה שוב | לא |
| **SignalR / משתמש מתנתק** | Automatic reconnect בלקוח (0, 2, 5, 10, 30 שנ'). **אחרי כל Reconnect הלקוח טוען מחדש מה-REST** (‏`resynced$`), וה-DB הוא מקור האמת, כך שהודעה שהוחמצה בזמן הניתוק לא "נעלמת". בזמן הניתוק המשתמש נחשב Offline ומקבל Web Push | לא |
| **דיסק ה-Agent נהרס** | SQLite שורד קריסת תהליך או שרת, אבל **לא** אובדן הדיסק עצמו. בייצור: תיקיית הנתונים על Volume עם גיבוי/שכפול, או שני Agents. אם המקור שולח שוב, השרת לא ייצור כפילות בזכות ה-Unique על `(SourceId, ExternalId)` | אירועים שאושרו ועוד לא נמסרו, אם אין גיבוי |
| **שירות Web Push** | כשל נרשם בלוג ולא מפיל את הפעולה העסקית (הנתונים כבר נשמרו). Subscription שפג (`410 Gone`) נמחק אוטומטית | ההתראה עלולה לא להגיע, אבל האירוע מופיע במסך בכניסה הבאה |
| **מקור שולח זבל / מציף** | ‏`400` לפני שנכנס לתור; Rate limit לכל מקור; Dead-letter להודעה שהשרת דחה, כך שהודעה רעה לא חוסמת את התור | – |

**עיקרון מנחה:** התראות הן **Best-effort** ונשלחות **אחרי Commit**. מעולם לא מודיעים על משהו שלא נשמר, וכשל התראה (כולל כשל בשליפת רשימת הנמענים) לא מבטל פעולה עסקית.

**הפער הידוע ואיך הייתי סוגרת אותו:** אם השרת קורס בדיוק בין ה-Commit לשליחה, ההתראה לא תישלח. משתמש מחובר לא מפסיד מידע (הוא נטען מחדש מה-DB אחרי Reconnect), אבל טכנאי עם דפדפן סגור לא יקבל Push על ההקצאה. הפתרון המלא הוא **Transactional Outbox בשרת**: שורת התראה נשמרת **באותה טרנזקציה** של האירוע, ו-Background worker שולח אותה ומסמן "נשלח". במטלה בחרתי לא לממש אותו, כדי לשמור על פשטות, ואני מציגה אותו כשלב הבא.

---

## 8. תקשורת בזמן אמת והתראות – שני מצבים

### 8.1 ההפרדה
| | מצב א' – מחובר | מצב ב' – דפדפן סגור |
|---|---|---|
| טכנולוגיה | **SignalR** (WebSocket, נפילה ל-SSE/Long polling) | **Web Push** (VAPID) + **Service Worker** |
| מי מחזיק את הערוץ | השרת שלנו (חיבור פתוח) | ספק ה-Push של הדפדפן (FCM / Mozilla / Apple) |
| תוצאה | עדכון UI מיידי ללא רענון + Toast | התראת מערכת הפעלה. לחיצה פותחת את הדפדפן **ישירות במסך הרלוונטי** (`url` ב-Payload, ‏`notificationclick` ב-SW) |
| מצב נשמר ב | זיכרון (`IPresenceTracker`) | טבלת `PushSubscriptions` |

### 8.2 כיצד נשמר ה-Subscription של כל משתמש
1. המשתמש לוחץ "קבל התראות גם כשהדפדפן סגור" (בקשת הרשאה חייבת לבוא מפעולת משתמש).
2. Angular רושם `push-sw.js` ומבצע `pushManager.subscribe` עם ה-VAPID Public Key שמתקבל מהשרת.
3. ה-Subscription ‏(Endpoint + ‏`p256dh` + ‏`auth`) נשלח ל-`POST /api/push/subscriptions` ונשמר מול **המשתמש המחובר** (משתמש יכול להחזיק כמה מכשירים).
4. בכל Login מתבצע רענון שקט: אם ההרשאה קיימת, ה-Subscription נשלח שוב ו"נקשר" למשתמש הנוכחי (מכשיר משותף בין משמרות). Endpoint ייחודי, כך שאין כפילויות.

### 8.3 כיצד השרת יודע באיזה מצב נמצא כל משתמש
`NotificationsHub.OnConnectedAsync/OnDisconnectedAsync` מעדכנים את `IPresenceTracker` (‏userId → קבוצת ConnectionIds). משתמש עם חיבור אחד לפחות נחשב **Online**. זה גם מה שמזין את לוח הסטטוס "מחובר/לא מחובר" של הטכנאים אצל הסדרן (ומשודר לסדרנים בזמן אמת).

### 8.4 המעבר בין המצבים
כל קוד עסקי קורא **רק** ל-`NotificationService`, שמחליט:
```
online  = users.Where(presence.IsOnline)  → IRealtimeNotifier (SignalR)
offline = users.Except(online)            → IPushNotifier (Web Push)
```
* סגירת דפדפן מנתקת את SignalR, המשתמש הופך Offline, וההתראה הבאה תגיע ב-Push.
* פתיחת דפדפן מחברת את SignalR, וה-Store טוען הכול מה-REST, כך שכל מה שקרה בזמן הסגירה מוצג.
* **מקרה קצה:** הדפדפן פתוח אבל הלשונית ברקע. השרת רואה Online ושולח SignalR, והלקוח מציג התראת מערכת דרך ה-Service Worker (`document.hidden`).
* **"מחובר" אינו הוכחת מסירה:** החיבור יכול ליפול רגע לפני השליחה. להתראות קריטיות (הקצאה, העברה) הייתי שולחת בייצור **גם** Push וגם SignalR, עם מזהה התראה ייחודי, והלקוח מציג כל מזהה פעם אחת בלבד.
* **סקיילינג:** `InMemoryPresenceTracker` מתאים לשרת יחיד. בכמה מופעים: Redis Backplane ל-SignalR (או Azure SignalR Service) + מימוש Redis ל-`IPresenceTracker`, עם אותו ממשק בלי שינוי בקוד העסקי.

### 8.5 מה מומש
* **מצב א' – מומש מלא ונבדק:** סדרן מקבל `EventCreated`; טכנאי מקבל `EventAssigned`; שני הצדדים ב-Transfer; Presence חי (בדיקות אינטגרציה + הרצה בדפדפן).
* **מצב ב' – מומש בקוד מקצה לקצה** (Service Worker, Subscribe, שמירה, שליחה עם VAPID, ניקוי Subscriptions פגים). מסירה בפועל דורשת דפדפן אמיתי מול שירות Push ומפתחות VAPID (הוראות ב-README). בסביבת Headless לא ניתן לאמת מסירה בפועל.

---

## 9. Trade-offs ובחירות טכנולוגיות מנומקות

| החלטה | חלופות | נימוק / Trade-off |
|---|---|---|
| **‏.NET 10 + Angular 20** | Python בצד שרת | ה-Stack של המשרד. צוות אחד, כלים אחידים. ‏.NET 10 הוא LTS |
| **Clean Architecture (4 שכבות)** | פרויקט אחד / Vertical slices | הפרדת אחריות ברורה ובדיקות Domain טהורות. **מחיר:** יותר קבצים ופרויקטים, שמשתלם במערכת שתגדל ותתוחזק שנים ע"י צוות |
| **Repositories צרים מעל EF** | שימוש ישיר ב-DbContext ב-Use cases | ה-Application לא תלוי ב-EF, ולכן קל לבדוק ולהחליף. **מחיר:** שכבה נוספת (EF כבר UoW/Repository). לכן הממשקים "צרים" לפי Use case ולא Generic Repository |
| **Minimal APIs** | Controllers | פחות Boilerplate, ביצועים טובים, קיבוץ לפי Feature (`MapGroup`). ב-.NET 10 ממוצבים כברירת המחדל |
| **בלי MediatR** | MediatR / CQRS מלא | מספר Use cases קטן. קריאה ישירה לשירות פשוטה וברורה יותר, ובלי תלות ברישיון מסחרי (MediatR v13+). אפשר להוסיף כשיידרשו Pipeline behaviors |
| **SignalR** | WebSocket גולמי / SSE / Polling | Reconnect, Groups, Users, Fallback, אינטגרציה עם JWT ו-Scale-out מובנים. **מחיר:** תלות בספרייה (סטנדרטית במיקרוסופט) |
| **Web Push סטנדרטי** | FCM ישירות / אפליקציה Native | סטנדרט W3C, עובד ב-Chrome/Edge/Firefox ו-Safari (iOS 16.4+ כ-PWA), ללא Vendor lock-in. **מחיר:** ב-iOS נדרשת התקנה כ-PWA |
| **Outbox ב-SQLite ב-Agent** | תור בזיכרון / Broker מקומי / קבצים | עמיד לקריסה, אפס ניהול, טרנזקציוני. **מחיר:** לא משותף בין מופעי Agent (כל Agent עם תור משלו – מקובל) |
| **State machine ידני** | Stateless library | ראו 4.3 |
| **GUID מה-Domain** | Identity מה-DB | ה-Aggregate יודע את המזהה שלו לפני השמירה (היסטוריה, התראות). **מחיר:** פיצול אינדקס (ראו 5) |
| **ConcurrencyStamp (Guid)** במקום `rowversion` | `rowversion` של SQL Server | עובד גם ב-SQLite (בדיקות ודמו). **מחיר:** האפליקציה אחראית לעדכן אותו (מרוכז ב-`Touch()`) |
| **ספק DB ניתן להחלפה (SqlServer/Sqlite)** | SQL Server בלבד | בדיקות אינטגרציה מהירות ללא תשתית, והרצת דמו ללא התקנה. **מחיר:** הבדלי ספקים קטנים (טופלו: מיון `DateTimeOffset` ב-SQLite). ייצור = SQL Server בלבד, עם Migrations |
| **Signals + Zoneless ב-Angular 20** | RxJS Store / NgRx | State קטן וברור. Signals הם הכיוון של Angular, ו-Zoneless משפר ביצועים. NgRx = Overkill לגודל הזה |
| **Modular Monolith (שרת אחד עם שכבות)** | Microservices | בנפח הנתון שירות אחד פשוט יותר לפריסה, לניטור ולטרנזקציות. ההפרדה לשכבות ולממשקים מאפשרת לפצל בעתיד לפי צורך (למשל שירות התראות) |
| **SQL Server** | NoSQL | הנתונים רלציוניים (אירוע, הקצאה, היסטוריה, משתמשים), צריך טרנזקציות ו-Concurrency. זה גם ה-Stack של המשרד |
| **Central Package Management** | גרסאות בכל csproj | גרסה אחת לכל חבילה בכל הפתרון, עדכוני אבטחה במקום אחד (טופלו פגיעויות ידועות ב-SQLitePCLRaw ו-Cryptography.Pkcs) |

---

## 10. מה מומש ומה נשאר ברמת Skeleton

| נושא | סטטוס |
|---|---|
| Flow: מקור → Agent → שרת → DB → התראה לסדרן | ✅ מלא, נבדק אוטומטית ובדפדפן |
| Agent: Webhook, אימות מקור, Outbox, Retry, Dead-letter, Health | ✅ מלא + 6 בדיקות אמינות |
| State Machine + היסטוריה + הרשאות | ✅ מלא + 42 בדיקות יחידה |
| הרשאות שרת (סדרן/טכנאי/Agent), Data scoping | ✅ מלא + בדיקות אינטגרציה |
| הקצאה, העברה בין טכנאים (שני הצדדים מקבלים עדכון), שינוי סטטוס, עדיפות, הערות | ✅ ממומש מעל ה-Domain; UI בסיסי |
| Presence טכנאים בזמן אמת | ✅ |
| Web Push (דפדפן סגור) | ✅ קוד מלא; מסירה בפועל דורשת VAPID + דפדפן אמיתי |
| בקשת טכנאי "לקחת" אירוע פנוי | 🟡 Stub: נשלחת התראה לסדרנים, והאישור = הקצאה. טבלת ClaimRequests ותהליך אישור בשלב הבא |
| מקור Pull | 🟡 דוגמה (`SimulatedSensorSource`) + ממשק `IEventSource` |
| OIDC, mTLS, Redis Backplane | 📐 תכנון בלבד (סעיפים 6, 8.4) |

---

## 11. שאלת בונוס – תמיכה במצב Offline

> תיאור High-Level בלבד.

### 11.1 מה נשמר מקומית בצד הלקוח ואיך
* **PWA**: ‏`@angular/service-worker` לשמירת ה-App Shell (HTML/JS/CSS), כך שהאפליקציה נפתחת גם ללא רשת.
* **IndexedDB** (למשל דרך Dexie.js), שלוש "טבלאות":
  * `events` – עותק של האירועים **המוקצים לטכנאי** (כולל `version`/`ConcurrencyStamp` והיסטוריה אחרונה). רק הנתונים הנחוצים, לא כל המערכת.
  * `outbox` – **פעולות** שבוצעו Offline (לא מצב סופי): `{ clientOperationId (GUID), eventId, type: StartWork|Complete|Comment|..., payload, baseVersion, createdAt }`. זה **אותו דפוס Outbox של ה-Agent**, בצד הלקוח.
  * `meta` – זמן סנכרון אחרון.
* ה-UI מבצע **Optimistic update** מקומי ומסמן "ממתין לסנכרון".
* אבטחה: מכשיר אבוד = נתונים מקומיים. מצמצמים את מה שנשמר, מנקים ב-Logout, ומשתמשים ב-Token קצר + Refresh token שתוקפו מוגבל.

### 11.2 סנכרון עם חזרת החיבור
1. זיהוי חזרת רשת (`online` event / Background Sync API, כשנתמך).
2. שליחת ה-Outbox **לפי הסדר** ל-Endpoint חדש: `POST /api/sync/operations` (Batch). כל פעולה כוללת `clientOperationId` ל-**Idempotency** (פעולה שנשלחה פעמיים לא תבוצע פעמיים, בדיוק כמו `IngestionId`).
3. השרת מריץ כל פעולה **דרך אותו Domain ואותו State Machine**, כי Offline לא עוקף כללים. הזמן שנרשם בהיסטוריה הוא `ClientPerformedAt` (מתי זה קרה בשטח) לצד `ServerReceivedAt`.
4. תשובה לכל פעולה: `Applied` / `Rejected (סיבה)` / `Conflict`.
5. לאחר מכן `GET /api/sync/changes?since=...` (Delta) לרענון המצב המקומי, ו-SignalR חוזר לעבוד כרגיל.

### 11.3 טיפול בקונפליקטים
הגישה: **פעולות (Commands) ולא "דריסת מצב"**, כך שרוב ה"קונפליקטים" נפתרים באופן טבעי ע"י ה-State Machine:
* **פעולות מצטברות** (הערות, עדכוני מיקום): תמיד מתמזגות (Append), אין קונפליקט.
* **מעבר סטטוס:** השרת מנסה להחיל את ה-Trigger על **המצב הנוכחי בשרת**.
  * חוקי (למשל הטכנאי סיים `Complete` כשהשרת עדיין ב-`InProgress`): מוחל.
  * לא חוקי (למשל הסדרן **ביטל** את האירוע בזמן שהטכנאי היה Offline, או **העביר** אותו לטכנאי אחר): הפעולה נדחית ומוחזרת כ-`409 Conflict`. הטכנאי רואה הודעה ברורה ("האירוע הועבר לרונית ב-10:42 – הפעולה שלך לא בוצעה"), והסדרן מקבל התראה שהייתה עבודה בשטח על אירוע שבוטל/הועבר, כי זה מידע תפעולי חשוב.
* **שדות שניתנים לעריכה** (עדיפות): Optimistic concurrency לפי `baseVersion`. במדיניות עסקית מוגדרת מראש **הסדרן גובר** על שדות ניהוליים, ו**הטכנאי גובר** על ממצאי השטח. אין "Last write wins" עיוור.
* כל החלטת קונפליקט נרשמת בהיסטוריה (שקיפות וביקורת).

### 11.4 מה ישתנה במערכת
| רכיב | שינוי |
|---|---|
| Angular | PWA + Service Worker, ‏IndexedDB, Outbox לקוח, Sync service, אינדיקציית "לא מסונכרן", מסך קונפליקטים |
| API | ‏`/api/sync/operations` (Batch, Idempotent), ‏`/api/sync/changes` (Delta), שדה `ClientPerformedAt` |
| DB | טבלת `ProcessedClientOperations` (‏Idempotency), ‏`Version` לאירועים, ‏`ClientPerformedAt` בהיסטוריה |
| Domain | ללא שינוי בכללים. זה היתרון של State Machine מפורש: אותם כללים חלים גם על פעולות שמגיעות באיחור |

---

## 12. פריסה, DevOps ותחזוקה בייצור

הפריסה מותאמת לסביבת מיקרוסופט ארגונית, כפי שאני עובדת היום:

| רכיב | אופן פריסה |
|---|---|
| **שרת מרכזי (API)** | IIS עם ASP.NET Core Module (In-process hosting) או Container. בכמה מופעים: Load Balancer עם Sticky sessions או Redis Backplane ל-SignalR, ותמיכה ב-WebSockets ב-IIS |
| **Agent** | Windows Service (‏`sc create` / installer) על שרת ברשת הקרובה למקורות, או ב-DMZ. ה-Outbox נשמר בתיקיית נתונים קבועה, ולא בתיקיית ההתקנה |
| **Angular** | Build סטטי (`ng build`) שמוגש מ-IIS או מאותו אתר של ה-API, עם URL Rewrite ל-SPA |
| **SQL Server** | ‏Migrations מופקים כסקריפט SQL (`dotnet ef migrations script`) שעובר בדיקת DBA לפני הרצה, ולא רצים אוטומטית מול ייצור |
| **סודות** | מפתחות, VAPID ו-Connection strings מגיעים מ-Azure Key Vault או ממשתני סביבה, ולא מקבצי הגדרות |

**Pipeline ב-Azure DevOps** (קובץ `azure-pipelines.yml` ב-Repository):
1. **CI על כל Pull Request:** ‏Build לכל הפתרון, הרצת 61 הבדיקות, ‏`ng build`, ו-Code Review חובה לפני Merge.
2. **CD:** ‏Publish של ה-API וה-Agent, הפקת סקריפט ה-Migration, ופריסה לסביבות Test → Staging → Production עם שערי אישור (Approvals) בין הסביבות.

**תחזוקה אחרי העלייה לייצור:**
* **ניטור:** ‏`/health` בשרת וב-Agent. ב-Agent מוחזרים עומק התור, מספר ההודעות ב-Dead-letter וגיל ההודעה הוותיקה ביותר. התראה תעלה אם התור גדל או ש-Dead-letter אינו ריק.
* **לוגים מובנים** (‏ILogger) עם מזהי `IngestionId` ו-`EventId`, כך שאפשר לעקוב אחרי אירוע אחד מהמקור ועד הסדרן. בשלב הבא: OpenTelemetry ו-Correlation Id לכל הרכיבים.
* **מדדים שהייתי מגדירה להם התראה:** גיל ההודעה הוותיקה בתור של ה-Agent, שיעור שגיאות בקליטה, זמן מקצה לקצה (מקור עד סדרן), מספר הודעות ב-Dead-letter, ואירועים שתקועים זמן רב באותו מצב (למשל `New` בלי הקצאה).
* **תחקור תקלה טיפוסית** ("אירוע לא הגיע לסדרן"): בודקים ב-Agent אם האירוע התקבל ובאיזה סטטוס הוא ב-Outbox. אחר כך בודקים בשרת לפי `IngestionId` אם נשמר. לבסוף בודקים בלוג ההתראות אם נשלח ב-SignalR או ב-Push.

