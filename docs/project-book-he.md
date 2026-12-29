# WiFi Heat Map — ספר פרויקט (טיוטה)

<a id="cover"></a>
## שער

- שם התלמיד: איתן בלנקי
- בית ספר: הולץ
- שנת לימודים: תשפ״ז
- שם המנחה, סמל שאלון, תעודת זהות ותאריך הגשה: להשלמה על ידי התלמיד
- שפת הפיתוח: C# / .NET 8
- מאגר: https://github.com/eitanb0710-ui/WifiHeatMap

> זוהי טיוטת תיעוד המתארת את המימוש במאגר. אין כאן תוצאות ניסויים או צילומי מסך שלא בוצעו. יש להשלים את הפרטים האישיים, הראיות וההיקף לפי דרישות המנחה.

## תוכן עניינים

- [א. ייזום והגדרת הבעיה](#initiation)
- [ב. אפיון ודרישות](#specification)
- [ג. ניתוח המערכת](#analysis)
- [ד. עיצוב וארכיטקטורה](#architecture)
- [ה. אלגוריתמים](#algorithms)
- [ו. מדריך למפתח](#code)
- [ז. תוכנית בדיקות](#tests)
- [ח. מדריך למשתמש](#manual)
- [ט. רפלקציה אישית](#reflection)
- [י. ביבליוגרפיה ונספחים](#references)

<a id="initiation"></a>
## א. ייזום והגדרת הבעיה

עוצמת קליטת הרשת האלחוטית בבית או במשרד אינה אחידה. המרחק מהנתב, קירות, חומרים שונים ומכשולים משפיעים על הקליטה. המשתמש מתקשה לדעת מראש היכן יהיה אזור חלש והיכן כדאי למקם נתב. המערכת משלבת תוכנית קומה, מדידות RSSI, מפה צבעונית ומודל חיזוי. מטרתה לסייע בהבנת הכיסוי ובבחירת מיקום נתב, ולא להבטיח כיסוי בפועל.

קהל היעד הוא משתמשי מחשב Windows המעוניינים לבחון שטח פנימי. גבולות הפרויקט: מדידות מקומיות במחשב, רשת נבחרת ומודל מקורב לקומה אחת; אין מדידה מלאה של הפרעות, עומס רשת או תלת־ממד.

### הייזום — הגדרת לקוח, יעדים והחלופות

לקוח הקצה הוא משתמש ביתי או מנהל רשת במשרד קטן, בעל מחשב Windows 10/11 עם מתאם Wi-Fi. מנהל המערכת הוא מי שמפעיל את שרת ה-TCP ואת מסד הנתונים; אין לו מסך ניהול משתמשים מיוחד. השרת מאפשר למשתמש לחזור לפרויקטים ממחשב אחר באותה רשת מורשית. היעדים: מדידת RSSI לפי מזהה BSSID; הצגת פערי קליטה; בדיקת מיקום נתב לפני התקנה; תיעוד ושיתוף דוח; שמירת נתונים מופרדת לפי חשבון. התועלת האפשרית היא הקטנת ניסוי וטעייה והבנת אזורים חלשים, ולא הבטחה לחיסכון כספי מדוד.

| כלי | מדידה | חיזוי לפי מבנה | מיקום נתבים אוטומטי | סגמנטציית חדרים |
|---|---|---|---|---|
| WiFi Heat Map | RSSI לפי BSSID | מרחק וקירות | רשת + חיפוש אבולוציוני של נתב אחד | ONNX תואם ו-OCR, או fallback |
| NetSpot | סקר מדידה | תכנון לפי קירות וחומרים | תכנון מיקומים; אופטימיזציה אוטומטית לא אומתה כאן | לא אומת במקור |
| Ekahau AI Pro | שילוב נתוני סקר | תכנון לפי חומר וקיבולת | Auto-Planner | לא אומת במקור |
| inSSIDer | סורק RSSI וערוצים | לא מתואר במקור שנבדק | לא מתואר | לא מתואר |

ההשוואה מבוססת על תיאורי המוצרים במקורות להלן, לא בדיקה מעשית או טענה שאפשרות שלא תועדה אינה קיימת. הפרויקט הלימודי אינו מחליף ציוד מדידה מקצועי. הוא מוגבל לקומה אחת, נתב אחד בחיזוי, סריקה ב-Windows, מדגם מוגבל ותלות במודל וב-OCR. חיזוי אינו מתחשב בתפוסת הערוץ, דינמיקה של משתמשים או החזרי גלים מורכבים.

<a id="specification"></a>
## ב. אפיון ודרישות

| דרישה | דרך המימוש |
|---|---|
| הרשמה והתחברות | ממשק WPF, בקשות מאובטחות לצד שרת, SQLite |
| ייבוא תוכנית קומה | תמונה ומערכת קואורדינטות |
| מדידה | סריקת Wi-Fi, בחירת BSSID ואיסוף נקודות |
| חיזוי | קנה מידה, נתב וירטואלי וקירות עם הנחתה |
| אופטימיזציה | הערכת מיקומים במרחב הפנימי וחיפוש מיקום מיטבי לפי פונקציית מטרה |
| ניהול פרויקטים | שמירה, טעינה, שינוי שם ומחיקה לפי חשבון |
| דוח | ייצוא PDF של תוצאות הפרויקט |

דרישות לא פונקציונליות: תגובתיות של הממשק בזמן סריקה, הודעות שגיאה, אימות קלט, הפרדת אחריות בין מחלקות, סודיות תעבורה, הפרדה בין נתוני המשתמשים ושמירה על תקינות מסד הנתונים. אין לטעון שהמערכת עמידה בכל תרחיש אבטחה ללא בדיקה.

### האפיון — משתמשים, לו״ז וניהול סיכונים

| סוג משתמש | פעולות מרכזיות |
|---|---|
| אורח | הרשמה, התחברות בסיסמה או Google |
| משתמש מזוהה | כיול, מדידות, תכנון, אופטימיזציה, ייצוא, שמירה וטעינה מקומית/בשרת, עריכת פרופיל, שינוי סיסמה ומחיקת חשבון |
| מפעיל שרת | הכנת תעודה ו-pin, הגדרת פורט/כתובת/DB, הפעלת השרת, שמירה על נתוני המשתמשים; ללא גישה דרך ממשק הלקוח של משתמש אחר |

| אבן דרך | תכנון מקורי (להשלמה) | מצב לפי המאגר |
|---|---|---|
| שרת והזדהות | — | קיימים |
| TLS ופרוטוקול מסגרות | — | קיימים |
| WLAN, דגימות ו-IDW | — | קיימים |
| קירות וחיזוי | — | קיימים |
| אופטימייזר ו-ONNX/OCR | — | קיימים בקוד; מודל ובדיקה נדרשים |
| ניהול הפעלות ופרויקטים | — | שולבו ב-main ב-29.12.2026 |
| חשבון ו-LAN | — | נוספו בעקבות דוח 28.12; בדיקת Windows נדרשת |
| PDF וספר | — | קוד ייצוא ותיעוד קיימים; ראיות להפעלה נדרשות |

| סיכון | השפעה | טיפול בקוד / פעולה נדרשת |
|---|---|---|
| ניתוק לקוח באמצע מסגרת | תקיעת שרת | תקרת אורך, timeout, try/catch; לבדוק |
| 33 חיבורים בו-זמנית | עומס | SemaphoreSlim מגביל 32 מטפלים; לבדוק המתנה |
| כניסות שגויות חוזרות | ניחוש סיסמה | מכסה לפי מייל ולפי IP, השהיה, BCrypt |
| pin שגוי | התחזות לשרת או אי-זמינות | דחייה לפני שליחת פרטים, הפצת pin מאומתת |
| כרטיס Wi-Fi או הרשאות מיקום | אין דגימות | הודעת שגיאה והרצת סריקה ברקע |
| מסכה שגויה או מודל חסר | מיקום שגוי | חלון בדיקה, fallback קלאסי מסומן; בדיקת מרפסת בפועל |
| מחיקה בטעות | אובדן פרויקט | אישור מחיקה ותיעוד שמירה מקומית |
| נתוני מדידה רגישים | חשיפת מבנה ו-BSSID | אין לפרסם נתונים אמיתיים ללא רשות; שרת בעל הרשאות |

<a id="analysis"></a>
## ג. ניתוח המערכת

### תרחישי שימוש
1. משתמש יוצר חשבון ומתחבר. במקרה של פרטים שגויים ההתחברות נדחית.
2. המשתמש מייבא תוכנית, בוחר רשת ומבצע מדידות בנקודות שונות.
3. במצב תכנון המשתמש מכייל את קנה המידה, מצייר קירות ובוחר מיקום נתב.
4. המשתמש מבקש לחזות קליטה ולהמליץ על מיקום פנימי מתאים.
5. המשתמש שומר פרויקט בשרת, פותח אותו שוב או מוחק אותו. השרת מאמת בעלות.
6. המשתמש מייצא דוח ומסיים את ההפעלה.

### זרימת נתונים
```mermaid
flowchart LR
    U[משתמש] --> C[לקוח WPF]
    W[מתאם Wi-Fi] --> C
    C --> H[חישוב מפה וחיזוי]
    H --> C
    C <-->|TCP / TLS / framed JSON| S[שרת C#]
    S <--> D[(SQLite)]
    C --> P[PDF]
```

### הניתוח — פירוק יכולות לפעולות ואובייקטים

| צד | יכולת ומהות | פעולות | אובייקטים |
|---|---|---|---|
| שרת | הרשמה | בדיקת מייל, שם וסיסמה; גיבוב והוספה | RequestRouter, AuthService, UserRepository |
| שרת | התחברות | הגבלת ניסיונות, אימות BCrypt או Google, יצירת token | AuthService, LoginAttemptLimiter, SessionRepository |
| שרת | ניהול הפעלה | אימות, תוקף, החלפה וביטול | SessionRepository |
| שרת | פרויקטים | זיהוי בעלים; CRUD; אימות JSON והעברה | ProjectProtocol, ProjectRepository |
| שרת | ניהול חשבון | טעינת פרופיל, שינוי שם, אימות מחדש ושינוי סיסמה/מחיקה | RequestRouter, AuthService, UserRepository |
| שרת | ריבוי לקוחות | האזנה, TLS, פענוח, החזרת תשובה | TcpServer, ClientHandler, FrameCodec |
| לקוח | מדידה | סריקה, BSSID, קואורדינטות, IDW | WifiScannerService, SamplePoint, HeatMapRenderer |
| לקוח | תכנון | כיול, חומרי קיר, קו התנגשות והנחתה | WallSegment, WallMaterial, HeatMapRenderer |
| לקוח | אופטימיזציה | מסכת פנים, נקודות כשרות, ניקוד מועמדים וחיפוש | IndoorAreaMask, RouterOptimizer |
| לקוח | התמדה | JSON, תמונה, דגימות, קירות ושמירה אטומית או בשרת | ProjectStorage, NetworkClient |
| לקוח | דוח | הפקת מפות, טבלאות ומתודולוגיה | WifiPdfReportService, MapReportRenderer |

<a id="architecture"></a>
## ד. עיצוב וארכיטקטורה

הלקוח אחראי על תצוגה, סריקת חומרה, עריכה, חישוב חזותי וייצוא. השרת הוא מקור הסמכות עבור זהות המשתמש והפרויקטים השמורים. הוא אינו רק מעביר הודעות: הוא מטפל באימות, מפעיל כללים עסקיים ומבצע פעולות מסד נתונים. ניהול החשבון כולל עדכון שם, החלפת סיסמה עם אימות מחדש וביטול הפעלה, ומחיקת חשבון עם מחיקה מדורגת של פרויקטים.

| רכיב | אחריות |
|---|---|
| DashboardWindow (partial files) | ניהול ממשק, מדידה, תכנון ופרויקטים |
| WifiScannerService | קריאת תוצאות סריקה |
| HeatMapRenderer | יצירת תצוגה צבעונית |
| IndoorAreaMask / ClassicalIndoorAreaMask | זיהוי אזורים אפשריים לתכנון |
| RouterOptimizer | חיפוש מיקום נתב |
| WifiPdfReportService | הפקת דוח |
| NetworkClient | תקשורת עם השרת |
| TcpServer / ClientHandler / RequestRouter | קבלת חיבורים וטיפול בבקשות |
| AuthService / SessionRepository | אימות וניהול הפעלות |
| ProjectProtocol / ProjectRepository | הרשאות ושמירת פרויקטים |
| UserRepository | אחסון חשבונות |
| FrameCodec | קידוד ופענוח הודעות |

### מסד נתונים

```mermaid
erDiagram
    USERS ||--o| SESSIONS : has
    USERS ||--o{ PROJECTS : owns
    PROJECTS ||--o{ SAMPLES : contains
    PROJECTS ||--o{ WALLS : contains
```

טבלת Users מכילה מזהה, שם, דוא״ל וערך אימות. Sessions מכילה גיבוב אסימון ותאריך תפוגה. Projects מכילה מזהה בעלים, שם ומטא־נתונים; Samples ו-Walls מכילות שורות נפרדות וסדר תצוגה. ConsumedGoogleTokens מכילה גיבובי אסימוני Google שכבר נוצלו ותפוגה. קשרי מפתח זר מאפשרים מחיקה עקבית. כל שאילתה לפרויקט מסוננת לפי זהות שהשרת הפיק מהאסימון, ולא לפי כתובת דוא״ל שסיפק הלקוח.

### פרוטוקול ואבטחה

הלקוח והשרת מקימים חיבור TLS עם אימות תעודה מוצמדת. כל הודעה רגילה מתחילה בארבעה בתים המציינים אורך בסדר big-endian ולאחריהם JSON בקידוד UTF-8. מגבלת ההודעה הרגילה היא 64 KiB; העברת פרויקט מורשה מוגבלת ל-8 MiB. nonce חד־פעמי מקשר בקשה לחיבור. השרת מגביל ניסיונות התחברות ושומר גיבובי אסימונים ולא אסימוני הפעלה גולמיים. התחברות חדשה מחליפה הפעלה קודמת, והתנתקות מבטלת אותה. אסימון גנוב בתוקף עדיין מהווה סיכון; הגבלת ניסיונות בזיכרון מתאפסת באתחול. זהו שרת שמאזין מקומית כברירת מחדל, עם אפשרות הדגמת LAN מוגבלת, לא שירות אינטרנט מוכן לפריסה. פרטים נוספים: [פרוטוקול](network-protocol.md), [הפעלות](sessions.md), [אחסון](server-projects.md).

### עיצוב וארכיטקטורה — רצפים ומבני נתונים

```mermaid
sequenceDiagram
    participant C as WPF
    participant S as ClientHandler
    participant A as AuthService
    participant D as SQLite
    C->>S: TCP + TLS; check pinned certificate
    S-->>C: Challenge nonce
    C->>S: LOGIN (email, password, nonce)
    S->>A: Validate credentials and rate limit
    A->>D: Query BCrypt hash, issue session
    D-->>A: Account and token digest storage
    S-->>C: ProtocolResponse with token
    C->>C: DPAPI protect token
```

```mermaid
flowchart TD
    A[MainWindow login] -->|verified| B[DashboardWindow]
    A --> C[Registration / Google]
    C --> A
    B --> D[Live Survey]
    B --> E[Predictive Plan]
    E --> F[Indoor mask preview]
    E --> G[Optimize router]
    B --> H[Server projects]
    B --> I[Account settings]
    B --> J[User manual]
    B --> K[PDF report]
    I -->|password changed or deleted| A
    B -->|logout| A
```

טבלת מבני נתונים: Users.Id הוא INTEGER ומפתח ראשי; Users.Name, Email ו-Password הם TEXT; Email ייחודי ו-Password מכיל BCrypt או סימון חשבון Google. Projects.Id ו-UserId הם INTEGER (מפתח זר), Name ו-MetadataJson הם TEXT; UpdatedAt הוא INTEGER. Sessions.UserId מפתח זר, TokenHash הוא TEXT ייחודי, ExpiresAt INTEGER. Samples ו-Walls נקשרות ב-ProjectId ומספר סידורי; הקואורדינטות וה-RSSI מסוג REAL. מחיקה של משתמש מוחקת ישויות תלויות באמצעות ON DELETE CASCADE. לדוגמה סינתטית בלבד: משתמש מזהה 1, name Test, כתובת test@example.test, גיבוב לא מוצג; פרויקט מזהה 1, UserId 1, שם Demo.

קובץ WifiMapProject: Format (string), Version (int), FloorPlanFileName ו-FloorPlanBase64 (string), MapUnitsPerMeter (double), ScaleCalibrated (bool), SurveyBssid/SurveySsid (string?), Samples (List של SurveySampleData: X,Y,Rssi מסוג double), Walls (List של WallData: X1,Y1,X2,Y2,CustomAttenuationDb מסוג double, Material string), RouterPosition (MapPointData? עם X,Y), ShowPredictiveWorkspace (bool). המידע נשמר בגרסת פורמט 1. המקומי מגביל את הקובץ ל-40 MiB; העברה ברשת ל-8 MiB. השרת מפריד דגימות וקירות לטבלאות.

טבלת הודעות מלאה: [docs/network-protocol.md](network-protocol.md). דוגמת מסגרת JSON ללא אסימון אמיתי: {"Command":"LIST_PROJECTS","Arguments":["test-token"],"Nonce":"test-nonce"}. זו דוגמת מבנה בלבד, לא בקשה תקפה. תשובה כוללת Success, Code ובמידת הצורך Projects, Token או נתוני חשבון. ב-SAVE_PROJECT נשלחת תשובת Ready לפני העברת הפרויקט. חיבור אחד לכל פקודה נבחר לצורך פישוט בידוד שגיאות והגבלת זמן, במחיר תקורה של handshake בכל פעולה.

### 1 חלופות אלגוריתמיות ואבטחה

IDW פשוט לחישוב ואינו דורש התאמת מודל סטטיסטי; Kriging משתמש במודל שונות מרחבית ועשוי לחשב אי-ודאות אך דורש יותר הנחות ונתונים. אינטרפולציה לינארית על משולשים מוגבלת על ידי פיזור הדגימות. מודל path loss מבטא בקירוב RSSI(d)=Ptx−(20·log10(d)+40)−ΣLwalls בהתאם לקוד. Ray tracing מלא מדויק יותר פוטנציאלית אך דורש מידע גאומטרי ופיזיקלי רב יותר. חיפוש רשת בוחן מיקומים בדידים; האלגוריתם האבולוציוני בקוד משפר מועמדים לאורך 20 דורות, אוכלוסייה 32 ו-4 אליטות. Crossover משלב מועמדים, mutation משנה מיקום, והמסכה מונעת בחירת נקודות שאינן מוגדרות פנימיות. אין הוכחת אופטימום גלובלי. זיהוי ONNX משתמש במודל תואם, לא אימון עצמאי; OCR מסייע לגלות תוויות חוץ.

TLS מגן על סודיות ושלמות התעבורה; pinning מצמצם סיכוני MITM בתנאי שה-pin הופץ בערוץ אמין. אין לדלג על בדיקת hostname. SQL injection מצטמצם באמצעות פרמטרים, BCrypt מאט ניחוש לא מקוון, ושמירת SHA-256 של token אקראי מגינה מפני שימוש ישיר בנתון מתוך DB. מגבלות כמות וגודל ופסקי זמן מצמצמים DoS אך אינם הגנה מוחלטת. הגבלת login בזיכרון מתאפסת באתחול; IP משותף עלול להיחסם. DPAPI מגן על ההפעלה המקומית אך תהליך זדוני תחת אותו חשבון Windows עדיין עלול לגשת אליה. אין חשיפה מומלצת לאינטרנט. יש להשתמש בנתוני דמה בבחינה.

<a id="algorithms"></a>
## ה. אלגוריתמים

### מדידה והערכת כיסוי
RSSI נמדד ב-dBm; ערך פחות שלילי מציין באופן כללי אות חזק יותר. אינטרפולציית IDW מעריכה ערך בנקודה שלא נמדדה באמצעות ממוצע משוקלל של דגימות סמוכות. משקל טיפוסי הוא אחד חלקי המרחק בחזקת p. מדידה ישירה אינה שווה לחיזוי, ו-IDW אינה Kriging: אין להציג את השניים כאותו אלגוריתם. צבע ירוק מציין כיסוי חזק יותר ואדום חלש יותר.

### מודל חיזוי
מודל איבוד נתיב לוגריתמי מתאר ירידה בעוצמה עם המרחק. קירות שנחתכים במסלול שבין הנתב לנקודה מוסיפים הנחתה בהתאם לחומר. זהו קירוב: החזרי גלים, אנשים, ריהוט ותדרים גורמים לסטייה. יש לכייל פיקסלים למטר באמצעות מרחק ידוע.

### אופטימיזציה וזיהוי פנים
פונקציית המטרה מעריכה כיסוי משוער על רשת נקודות פנימיות. החיפוש משווה מועמדים ומנסה להימנע ממיקומים מחוץ למבנה. מסכת פנים יכולה להיווצר ממודל ONNX תואם או מאלגוריתם קלאסי המבוסס על התמונה. האפשרות הקלאסית אינה בינה מלאכותית ועלולה לסווג מרפסות באופן שגוי. זיהוי תוויות OCR תלוי בשפה זמינה במערכת. אין להציג דיוק מסוים או הצלחה עקבית ללא ניסויים.

<a id="code"></a>
## ו. מדריך למפתח

הפתרון כולל לקוח WPF ושרת Console, מבוססי .NET 8. התקנת חבילות מתבצעת באמצעות NuGet. יש להגדיר את התעודה בהתאם לתיעוד, להפעיל את שני הפרויקטים ולוודא שהשרת מאזין. הגדרת תיקיית מסד הנתונים ופורט נעשית באמצעות משתני סביבה עם ברירות מחדל מתועדות ב-README. אין לפרסם קבצים סודיים או מסד נתונים אישי.

מומלץ לעיין בקוד לפי סדר: Program, TcpServer, ClientHandler, FrameCodec, AuthService, UserRepository, SessionRepository, ProjectRepository, NetworkClient, DashboardWindow, WifiScannerService, IndoorAreaMask, RouterOptimizer ו-WifiPdfReportService. בנספחים יש להסביר לכל מחלקה את הקלט, הפלט, פעולותיה ותלויותיה ולצרף קוד מקור עדכני.

### הקוד — מודולים, חוזים ודוגמאות

| מודול | תפקיד |
|---|---|
| System.Net.Sockets, System.Net.Security | TCP ו-SslStream |
| System.Security.Cryptography, X509Certificates | גיבוב, token אקראי, pin, תעודה, DPAPI |
| System.Text.Json | קידוד הודעות וקובץ פרויקט |
| Microsoft.Data.Sqlite | פקודות SQL, טרנזקציות |
| BCrypt.Net | גיבוב ואימות סיסמה |
| Google.Apis.Auth | אישורי Google |
| Microsoft.ML.OnnxRuntime | הסקת מודל |
| Windows.Media.Ocr | זיהוי טקסט |
| System.Runtime.InteropServices | P/Invoke וזיכרון לא מנוהל |
| QuestPDF | עימוד ויצירת PDF |
| WPF | XAML, Canvas, bitmap, אירועים |

חוזי פעולות מרכזיות:

| מחלקה ופעולה | קלט | פלט / אחריות |
|---|---|---|
| TcpServer.RunAsync | CancellationToken | Task; מאזין ומעביר טיפול ל-ClientHandler |
| ClientHandler.HandleAsync | TcpClient, CancellationToken | Task; חיבור TLS, nonce ובקשה מוגבלת |
| RequestRouter.ProcessAsync | ProtocolRequest וכתובת | ProtocolResponse; ניתוב פקודה |
| AuthService.LoginAsync | מייל, סיסמה, כתובת | תשובה עם token או שגיאה |
| UserRepository.UpdatePasswordAsync | id, hash קודם וחדש | bool; עדכון וביטול הפעלה בטרנזקציה |
| SessionRepository.GetUserIdAsync | token | long?; מזהה משתמש מאומת או null |
| ProjectRepository.SaveAsync | owner, id?, name, JSON | long?; שמירה מורשית |
| FrameCodec.ReadAsync | Stream ו-token ביטול | טיפוס JSON; דחיית אורכי מסגרת לא חוקיים |
| TlsConfiguration.ValidateServerCertificate | תעודה, שגיאות TLS, pin | bool |
| WifiScannerService.ScanNetworks | ללא | List של AccessPointInfo |
| HeatMapRenderer.PredictRssi | מיקום נתב ונקודה, קירות, קנה מידה | double ב-dBm |
| IndoorAreaMask.Detect | BitmapSource, מידות וקירות | מסכה או שגיאה במודל לא תואם |
| RouterOptimizer.FindBest | תמונת קומה, קירות ומצב תכנון | RouterOptimizationResult |
| ProjectStorage.Serialize/Deserialize | מודל פרויקט ותמונה / JSON | string / LoadedWifiMapProject |
| AccountSettingsWindow | token מוכר ללקוח | UI; פעולות חשבון דרך השרת |

דוגמאות קוד קצרות מן המימוש:
```csharp
int length = BinaryPrimitives.ReadInt32BigEndian(header);
if (length <= 0 || length > MaxFrameBytes)
    throw new InvalidDataException("Invalid incoming frame size.");
```
האורך נבדק לפני הקצאת buffer. השרת משתמש בקריאה מלאה כדי לטפל ב-TCP, שאינו מבטיח התאמה בין send ל-read.

```csharp
private readonly SemaphoreSlim _slots = new(32, 32);
await _slots.WaitAsync(cancellationToken);
```
הקצאת חריץ מתבצעת לפני קבלת חיבור; בסיום הטיפול השרת משחרר אותה.

```csharp
CryptographicOperations.FixedTimeEquals(
    SHA256.HashData(certificate.GetRawCertData()), trustedPin)
```
ההשוואה היא לטביעת האצבע המקומית ולא למידע מהחיבור הראשון. נבדקים גם תוקף ושם התעודה.

P/Invoke: במחלקת WifiScannerService מופעלות WlanOpenHandle, WlanScan, WlanGetNetworkBssList ו-WlanFreeMemory. בקוד BSS entry בגודל 360, offsets 0 (אורך SSID), 4 (בתי SSID), 40 (BSSID), 56 (RSSI). ערכים אלה חייבים להתאים ל-ABI של Windows. יש להסביר בבחינה מדוע בודקים ספירת רשומות וגודל זיכרון ומדוע משחררים את ההקצאה ב-finally. סריקה ברקע עם Task.Run שומרת על UI; מספר גרסת survey מונע הוספת דגימה ישנה לאחר החלפת מפה.

<a id="tests"></a>
## ז. תוכנית בדיקות

ב-29.12.2026 עברו בניית Windows ו-38 בדיקות אוטומטיות ב-GitHub Actions ([הרצה 52486340125](https://github.com/eitanb0710-ui/WifiHeatMap/actions/runs/52486340125)). ראיות: [תוצאות הבדיקה](test-results.md). להלן בדיקות ידניות להשלמה.

| מזהה | פעולה | תוצאה צפויה | תוצאה בפועל |
|---|---|---|---|
| T01 | הפעלת שני הפרויקטים | השרת מאזין והממשק עולה | להשלמה |
| T02 | הרשמה חדשה והרשמה כפולה | הראשונה מצליחה והשנייה נדחית | להשלמה |
| T03 | סיסמה שגויה וניסיונות חוזרים | דחייה והגבלת ניסיונות | להשלמה |
| T04 | התנתקות וכניסה מחדש | אסימון קודם אינו שמיש | להשלמה |
| T05 | שמירת פרויקט ופתיחה לאחר הפעלה מחדש | נתונים זהים | להשלמה |
| T06 | התחברות לחשבון אחר | אין גישה לפרויקט זר | להשלמה |
| T07 | שינוי שם ומחיקה | הרשימה מתעדכנת | להשלמה |
| T08 | סריקה בזמן שימוש בממשק | הממשק מגיב | להשלמה |
| T09 | מפה עם מרפסת | ההמלצה נבדקת מול שטח פנימי אמיתי | להשלמה |
| T10 | השוואת מדידות לחיזוי | חישוב שגיאה בפועל | להשלמה |
| T11 | הרצה ללא מודל AI | מוצגת הודעת fallback קלאסי | להשלמה |
| T12 | הרצה עם מודל מתאים | זיהוי פנים ודיוק נבדקים | להשלמה |
| T13 | ייצוא PDF | הדוח נפתח והתוכן קריא | להשלמה |

לבדיקת איכות החיזוי יש לאסוף נקודות אימות שאינן חלק מקבוצת המדידות לחיזוי, לחשב שגיאה מוחלטת ממוצעת ב-dB, ולדווח גם על נקודות עם סטייה גדולה. אין תוצאות אמת בפרק זה עד לביצוע הניסוי.

### בדיקות קופסה שחורה ואבטחה — תוספת

| בדיקה | פעולה | צפוי | בפועל |
|---|---|---|---|
| T14 | שינוי סיסמה עם סיסמה שגויה | נדחה | טרם נבדק |
| T15 | שינוי סיסמה נכונה | נדרשת התחברות חדשה; הישנה נדחית | טרם נבדק |
| T16 | מחיקת חשבון ניסוי עם פרויקט | חשבון ונתוני שרת נמחקים; קובץ מקומי נשאר | טרם נבדק |
| T17 | pin שגוי בלקוח | handshake נדחה | טרם נבדק |
| T18 | מייל עם תחביר SQL | נדחה או מטופל כנתון בלבד | טרם נבדק |
| T19 | הודעה מעל 64 KiB | נדחית לפני הקצאה | עבר ב-CI (מסגרת גדולה) |
| T20 | ניתוק באמצע מסגרת | החיבור נסגר ושרת ממשיך | עבר ב-CI (מסגרת קטועה); אינטגרציה טרם |
| T21 | 33 חיבורים במקביל | עד 32 מטופלים; היתר ממתינים/נדחים | טרם נבדק |
| T22 | קובץ מקומי פגום | הודעת שגיאה ללא שינוי הפרויקט | טרם נבדק |
| T23 | כרטיס Wi-Fi כבוי | הודעת סריקה/רשימה ריקה | טרם נבדק |
| T24 | חיבור LAN משני מחשבים | TLS תקין, רשימות נפרדות | טרם נבדק |
| T25 | ניסיונות אימות Google חוזרים | assertion משומש נדחה | בדיקת digest עברה ב-CI; Google אמיתי טרם |

יש להריץ scripts/test-all.ps1 ולשמור את תוצאת הקונסול. אין להחליף תוצאה אמיתית בהצהרת הצלחה. תעד לכל כשל תיקון, גרסת קוד ותאריך הרצה מחדש.

<a id="manual"></a>
## ח. מדריך למשתמש

פתח את הלקוח לאחר הפעלת השרת. צור חשבון או התחבר. טען תוכנית קומה, בחר רשת פעילה וכייל מרחק ידוע. במצב Survey בחר נקודות על התוכנית ובצע מדידות. במצב Planning הגדר קירות ונתב וירטואלי. הפעל את אפשרות החיזוי או המלצת המיקום ובחן את המפה. בחר שמירה מקומית או ניהול פרויקטים בשרת. ייצא PDF לפי הצורך.

יש להוסיף צילומי מסך אמיתיים לכל שלב: הרשמה, מסך ראשי, בחירת רשת, כיול, מדידות, קירות, חיזוי, המלצה, רשימת פרויקטים, הודעת שגיאה ודוח.

### מדריך התקנה והדגמה

עץ קבצים עיקרי:
```text
WifiHeatMap1.sln
Shared/                     protocol, TLS, configuration
WifiHeatMap1/               WPF and algorithms
  Models/floorplan_ai.onnx  optional local model
WifiHeatMapServer/           TCP, authentication, repositories
scripts/                    TLS setup, model install, tests
tests/SmokeTests/           automated tests
docs/                       project book and protocols
```

מסד הנתונים כברירת מחדל C:\MyDatabase\users.db; token מוצפן נמצא ב-%LOCALAPPDATA%\WifiHeatMap\session-token.dat; pin נמצא בתת-תיקיית tls. לפני הפעלה: התקן .NET 8 ו-Visual Studio Desktop Development, הרץ scripts/setup-local-tls.ps1, פתח את ה-sln והפעל שרת ולקוח. אפשר להגדיר LAN לפי [TLS setup](tls-setup.md); אין להעביר מפתח פרטי. להשלמת AI יש לבחור ONNX תואם ממקור ורישיון מאומתים באמצעות scripts/install-floorplan-model.ps1. בפרויקט קיימת חלופה קלאסית מסומנת.

צילומים לביצוע: מסך התחברות והרשמה; Dashboard לאחר תמונה וכיול; Live Survey עם 3+ דגימות; Predictive Plan עם קירות; חלון AI; תוצאת אופטימייזר; Server Projects; Account Settings; PDF; קונסול שרת ושני מחשבים. צלם רק חשבונות ותוכניות דמה, בלי סיסמאות, pin או מזהה רשת פרטי. אין להציג תרשים כאילו הוא צילום מסך.

<a id="reflection"></a>
## ט. רפלקציה אישית

להשלמה בידי התלמיד: מה למדתי על רשתות, אבטחה, OOP, ניהול תהליכים אסינכרוניים ו-SQLite? אילו תקלות פתרתי בעצמי? כיצד השתנה התכנון הראשוני בעקבות משוב המורה? מה הייתי משפר אילו היה לי זמן נוסף?

<a id="references"></a>
## י. ביבליוגרפיה ונספחים

- תיעוד .NET: https://learn.microsoft.com/dotnet/
- תיעוד WPF: https://learn.microsoft.com/dotnet/desktop/wpf/
- תיעוד SQLite: https://sqlite.org/docs.html
- תיעוד ONNX Runtime: https://onnxruntime.ai/docs/
- יש להוסיף מקורות מדויקים לאלגוריתמים, פרטי גרסת המודל ורישיונו, תאריך גישה וקישורים לפי דרישות המורה.
- נספחים להשלמה: קוד מקור מלא, תרשימי מחלקות, תוצאות בדיקות וצילומים, משוב JARVIS ותיעוד תיקונים.

### מקורות בסגנון APA (מידע טכני ומוצרים)

- Kalervo, A., Ylioinas, J., Häikiö, M., Karhu, A., & Kannala, J. (2019). *CubiCasa5K: A dataset and an improved multi-task model for floorplan image analysis*. https://arxiv.org/abs/1904.01920 — סגמנטציית תוכנית קומה; לא הוכחה שמודל ONNX המקומי הוא ההפצה המקורית.
- CubiCasa. (2019). *CubiCasa5K repository and license*. https://github.com/CubiCasa/CubiCasa5k — מקור הארכיטקטורה, כפוף לרישיון CC BY-NC 4.0 של המאגר; יש לברר רישיון קובץ הייצוא עצמו.
- Microsoft. (n.d.). *Native Wi-Fi API*. https://learn.microsoft.com/windows/win32/nativewifi/native-wifi-portal — קריאות WLAN.
- Microsoft. (n.d.). *SslStream class*. https://learn.microsoft.com/dotnet/api/system.net.security.sslstream — TLS וחיבור מאומת.
- Microsoft. (n.d.). *WPF documentation*. https://learn.microsoft.com/dotnet/desktop/wpf/ — ממשק ואירועים.
- SQLite. (n.d.). *Foreign key support*. https://sqlite.org/foreignkeys.html — קשרי ישויות ומחיקה מדורגת.
- ONNX Runtime. (n.d.). *ONNX Runtime documentation*. https://onnxruntime.ai/docs/ — הרצת inference.
- BCrypt.Net. (n.d.). *BCrypt.Net-Next*. https://github.com/BcryptNet/bcrypt.net — גיבוב סיסמאות.
- QuestPDF. (n.d.). *Documentation*. https://www.questpdf.com/ — בניית דוח.
- Shepard, D. (1968). A two-dimensional interpolation function for irregularly-spaced data. *Proceedings of the 1968 ACM National Conference*, 517–524. https://doi.org/10.1145/800186.810616 — רעיון IDW.
- NetSpot. (n.d.). *WiFi planning*. https://www.netspotapp.com/wifi-planning/ — השוואת חלופת תכנון.
- Cisco App Marketplace. (n.d.). *Ekahau AI Pro*. https://marketplace.cisco.com/en-US/apps/404912/ekahau-ai-pro — השוואת תכנון אוטומטי.
- MetaGeek. (n.d.). *Understanding RSSI in Wi-Fi networks*. https://downloads.metageek.com/training/understanding-rssi/ — השוואת סריקת RSSI.

### נספח: הכנה לבחינה

הסבר במילים שלך: לחיצת יד TCP (SYN, SYN-ACK, ACK), מדוע TCP מתאים לתעבורה אמינה ו-UDP דורש מנגנוני אמינות נוספים, מדוע framing נדרש גם ב-TCP, מה שונה בין encryption לבין authentication, מהו pin, מהו גיבוב סיסמה לעומת הצפנה, איך הפעלה נשללת ומדוע מזהה בעלים בשרת חשוב. הדגם מחלקה בשינוי קטן בקוד, ואיך נבדקת בפועל. עבור האופטימייזר: הסבר preprocessing, בחירת room class, סף 0.70, סינון תוכנית ומגבלות. הצג מקורות ומי סייע בפיתוח באופן כן.

נספח קוד מלא נמצא ב-[code-appendix.md](code-appendix.md); אפשר לחדש אותו באמצעות scripts/export-code-appendix.ps1 מהגרסה העדכנית. יש לצרף אותו למסמך ההגשה; לא לצרף database, תעודות, משקולות לא מורשות או פרטי משתמשים. על התלמיד להשלים רפלקציה אישית, פרטי שער, לו״ז מתוכנן לעומת בפועל, תוצאות בדיקות וצילומים אמיתיים. אין לטעון שהספר הסופי הושלם לפני כן.

