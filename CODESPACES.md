# הרצה ב-GitHub Codespaces (בלי להתקין כלום)

1. ב-GitHub: **Code** ← לשונית **Codespaces** ← **Create codespace on main**.
   ההקמה הראשונה לוקחת כמה דקות (התקנת .NET 10, Node 22 והחבילות).
2. בטרמינל שנפתח למטה:
   ```bash
   bash scripts/run-demo.sh
   ```
   הסקריפט מריץ את השרת (5100), את ה-Agent (5200) ואת ממשק ה-Angular (4200), על SQLite.
3. כשמופיע `Local: http://localhost:4200/`, פתחו את **Ports** ← שורה 4200 ← סמל הגלובוס (Open in Browser).
4. היכנסו כ-**dispatcher** / `Demo123!`.
5. פתחו טרמינל נוסף (`+`) ושלחו אירוע:
   ```bash
   bash scripts/send-event.sh
   ```
   האירוע מופיע מיד אצל הסדרן, בלי רענון.
6. בחלון Incognito (אותה כתובת) היכנסו כ-**tech1** / `Demo123!` והקצו לו את האירוע מחלון הסדרן.

עצירה: `Ctrl+C` בטרמינל של `run-demo.sh`. לוגים: `.demo/api.log`, `.demo/agent.log`.

> הערות: הפורט 4200 פרטי כברירת מחדל (רק מי שמחובר לחשבון ה-GitHub שלך רואה אותו). Web Push לא מוגדר בדמו הזה.
