# Журналювання, обробка помилок і безпека (Завдання №9)

Документ узагальнює архітектуру журналювання, стратегію обробки виключних ситуацій, централізовану валідацію вхідних даних, роботу з конфігурацією/секретами, результати базового аудиту безпеки WPF-застосунку **ShoSho** (.NET 10, EF Core + SQLite, MVVM) та сценарій демонстрації на захисті.

---

## 1. Архітектура журналювання та рівні логів

Журналювання в ShoSho реалізоване на базі **Serilog** (`Serilog.Extensions.Logging`, `Serilog.Sinks.File`, `Serilog.Sinks.Debug`), інтегрованого в стандартну абстракцію `Microsoft.Extensions.Logging` (`ILogger` / `ILogger<T>` / `ILoggerFactory`) у DI-контейнері (`src/ShoSho.UI/App.xaml.cs`).

### Конфігурація журналу
- **Шлях зберігання**: `%LOCALAPPDATA%\ShoSho\logs\shosho-YYYYMMDD.log` (поруч із локальною БД `shosho.db`).
- **Ротація та ліміти**: щоденна ротація (`RollingInterval.Day`), ліміт розміру файлу **5 МБ** (`rollOnFileSizeLimit: true`), зберігання останніх **14 файлів** (`retainedFileCountLimit: 14`).
- **Керування рівнями**: налаштовується у `src/ShoSho.UI/appsettings.json` (`Logging:LogLevel:Default = Information`, `Microsoft.EntityFrameworkCore = Warning`).
- **Формат запису**: `{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}`.
- **Приватність логів**: у журнал не записуються секрети, повні рядки підключення з обліковими даними чи вміст особистих нотаток/відгуків користувача — фіксуються лише технічні ідентифікатори (`ItemId`, назва категорії, URL, HTTP-статус, тип винятку).

### Використання рівнів логів

| Рівень | Призначення у ShoSho | Приклади подій |
| --- | --- | --- |
| `Debug` | Діагностика під час розробки | Вивід у Debug sink під час запуску з IDE |
| `Information` | Життєвий цикл і ключові бізнес-операції | Старт і завершення `App`, завантаження БД (`Items count`), створення/оновлення/видалення карток (`ItemId`), зміна статусу, збереження відгуку, створення/видалення категорій |
| `Warning` | Помилки валідації, відновлювані збої, спрацювання захисних правил | Відхилення невалідного введення (`InputValidator`, `ReviewRules`), блокування SSRF/небезпечного URL, заборонений `Content-Type`, перевищення 5 МБ, невалідні magic bytes, мережеві помилки `ImageCacheService`, пошкоджений або завеликий `categories.json` |
| `Error` | Збої користувацьких операцій і I/O | `DbUpdateException` / `SqliteException` у `MainViewModel` і `ItemDetailsViewModel`, помилки I/O у `CategoryStore`, неперехоплені винятки UI-потоку (`DispatcherUnhandledException`) та `UnobservedTaskException` |
| `Fatal` | Критичні збої запуску чи домену застосунку | Фатальний збій під час `App.OnStartup`, неперехоплений виняток `AppDomain.CurrentDomain.UnhandledException` |

---

## 2. Стратегія обробки виключних ситуацій

1. **Глобальні перехоплювачі (`src/ShoSho.UI/App.xaml.cs`)**:
   - `DispatcherUnhandledException`: логує повний виняток (`Error`), показує користувачу дружній `MessageBox` без stack trace, встановлює `e.Handled = true`.
   - `AppDomain.CurrentDomain.UnhandledException`: логує як `Fatal` із прапором `IsTerminating` і викликає `Log.CloseAndFlush()`.
   - `TaskScheduler.UnobservedTaskException`: логує як `Error` і викликає `e.SetObserved()`.
   - `OnStartup` обгорнутий у `try/catch` із резервною ініціалізацією логера (`EnsureFallbackLogging`), записом `Fatal` і коректним завершенням (`Shutdown(-1)`).
   - `MainWindow.MainWindow_Loaded` (`src/ShoSho.UI/MainWindow.xaml.cs`) обгорнутий у `try/catch` із логуванням `Error` і дружнім повідомленням.
2. **Розмежування бізнес-правил і системних помилок (`MainViewModel`, `ItemDetailsViewModel`)**:
   - Очікувані порушення бізнес-правил (`ArgumentException` з `ReviewRules` або `InputValidator`) логуються як `Warning` і показують користувачу зрозумілу підказку.
   - Системні збої (`DbUpdateException`, `SqliteException`, `IOException`, несподівані `Exception`) логуються з повним винятком як `Error`, а в UI (`StatusMessage` / `ErrorMessage`) виводиться лише узагальнене локалізоване повідомлення без сирих `ex.Message` чи `InnerException`.
3. **Надійність файлових і мережевих сервісів**:
   - `CategoryStore` (`src/ShoSho.UI/CategoryStore.cs`): прибрано мовчазні `catch`, додано логування `JsonException` / `IOException` / `UnauthorizedAccessException`, обмеження розміру файлу 1 МБ, фільтрацію невалідних записів і **атомарний запис** через `categories.json.tmp` → `File.Move(..., overwrite: true)`.
   - `ImageCacheService` (`src/ShoSho.UI/Services/ImageCacheService.cs`): окрема обробка `HttpRequestException`, `TaskCanceledException`, `IOException`, `UnauthorizedAccessException` із записом `Warning` у журнал та м'якою деградацією до placeholder-обкладинки.

---

## 3. Централізована валідація вхідних даних

Єдина точка правди винесена в доменний шар — `src/ShoSho.Core/Services/InputValidator.cs` (разом із `ReviewRules.cs`) і використовується у `AddItemWindow`, `CreateCategoryWindow`, `ItemDetailsViewModel` та `MainViewModel`:

- **Назва (`Title`)**: обов'язкова, після `Trim()` від 1 до 255 символів.
- **Опис / нотатка (`Description`) та відгук (`ReviewText`)**: до 2000 символів.
- **Оцінка (`Rating`)**: `null` або ціле число `1..5` + інваріант `ReviewRules` (редагувати оцінку/відгук можна лише для статусу «Вже всьо»).
- **Теги (`Tags`)**: кожен тег ≤ 50 символів, максимум 20 тегів на одну картку.
- **Адреса обкладинки (`PosterUrl`)**: опціональна; до 1000 символів, без керуючих символів, абсолютний `http://` або `https://` URL, який проходить анти-SSRF перевірку `InputValidator.IsSafeExternalHttpUrl(...)` (заборонені `file://`, `javascript:`, `localhost`, `*.local`, loopback і приватні/link-local IP).
- **Категорії (`CategoryName`, `CategoryIcon`)**: назва 1..50 символів, без керуючих символів, унікальна без урахування регістру; іконка до 10 символів без керуючих символів.

---

## 4. Аудит безпеки та виконані заходи

### Таблиця перевірених ризиків

| Перевірений ризик безпеки | Де перевірено | Статус | Виконані заходи |
| --- | --- | --- | --- |
| **SSRF і небезпечні URL-схеми** (`file://`, `localhost`, приватні/link-local мережі, cloud metadata) | `src/ShoSho.Core/Services/InputValidator.cs`, `src/ShoSho.UI/Services/ImageCacheService.cs`, `src/ShoSho.UI/ViewModels/MainViewModel.cs` | **Усунено** | Реалізовано єдину перевірку `InputValidator.IsSafeExternalHttpUrl(...)`: дозволено лише `http://` і `https://`; заблоковано `file://`, `ftp://`, `javascript:`, `data:`, `localhost`, `*.localhost`, `*.local`, loopback (`127.0.0.0/8`, `::1`, `::ffff:127.0.0.1`), `0.0.0.0/8`, приватні/link-local діапазони (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `169.254.0.0/16`, `100.64.0.0/10`, `fc00::/7`, `fe80::/10`, multicast/reserved). Перевірка діє на формі введення, у `ImageCacheService` (включно з редиректами до 3 переходів при `AllowAutoRedirect = false`) та при завантаженні старих записів із БД у `MainViewModel.CachePosterAsync` (небезпечний URL очищається, щоб WPF не завантажував його напряму). |
| **DoS при завантаженні обкладинок** (вичерпання ОЗП або диска) | `src/ShoSho.UI/Services/ImageCacheService.cs` | **Усунено** | Замінено `GetByteArrayAsync` на `GetAsync(..., HttpCompletionOption.ResponseHeadersRead)` із перевіркою `Content-Length`, потоковим читанням із лімітом `MaxImageSizeBytes = 5 МБ` та таймаутом 10 с. |
| **Підміна типу файлу** (HTML/скрипти/EXE під виглядом зображення) | `src/ShoSho.UI/Services/ImageCacheService.cs` | **Усунено** | Перевіряються `Content-Type` (`image/jpeg`, `image/png`, `image/webp`, `image/gif`) та сигнатури файлу `IsValidImageHeader` (magic bytes JPEG/PNG/WEBP/GIF) до запису на диск. |
| **Застарілий хеш MD5 → SHA-256** | `src/ShoSho.UI/Services/ImageCacheService.cs` | **Усунено** | `MD5.HashData` замінено на `SHA256.HashData`. У `src/` 0 згадок `MD5.` та `SHA1.`. |
| **SQL-ін'єкції** | Увесь `src/` | **Перевірено (ризик відсутній)** | Статичний пошук `FromSqlRaw` / `ExecuteSqlRaw` дав 0 збігів; усі runtime-запити параметризовані через EF Core LINQ. |
| **Path Traversal у шляху до БД SQLite** (`../../evil.db`) | `src/ShoSho.Infrastructure/Data/ShoShoDbContext.cs` | **Усунено** | Для всіх відносних шляхів `DataSource` перевіряється, що нормалізований `Path.GetFullPath(...)` лишається всередині `%LocalAppData%\ShoSho\`; при спробі виходу викидається `ArgumentException`. Збережено сумісність із `:memory:` та абсолютними шляхами у smoke-тестах. |
| **Секрети у відкритому коді та конфігурація** | `src/ShoSho.UI/App.xaml.cs`, `src/ShoSho.UI/appsettings.json`, `.gitignore` | **Усунено / Перевірено** | Підключено ланцюжок `appsettings.json` → `appsettings.Local.json` → `AddUserSecrets<App>` → `AddEnvironmentVariables("SHOSHO_")`. Оновлено `Microsoft.Extensions.Configuration.UserSecrets` до `10.0.0`. У `.gitignore` виключені `.env`, `appsettings.Local.json`, `*.key`, `*.pfx`, `*.db`, `logs/`. Статичний пошук захардкоджених секретів у `src/` дав 0 збігів. |
| **Небезпечна десеріалізація та пошкодження `categories.json`** | `src/ShoSho.UI/CategoryStore.cs` | **Усунено / Перевірено** | Використовується типізований `System.Text.Json` (0 згадок `BinaryFormatter`/`TypeNameHandling`), додано ліміт 1 МБ, фільтрацію невалідних записів і атомарний запис через `.tmp`. |
| **Витік технічних винятків (`ex.Message` / stack trace) у UI** | `src/ShoSho.UI/ViewModels/MainViewModel.cs`, `ItemDetailsViewModel.cs`, `App.xaml.cs`, `MainWindow.xaml.cs` | **Усунено** | Усі блоки `catch` для системних/БД/I/O винятків пишуть повний виняток у Serilog (`Error`/`Fatal`), а в UI відображається лише дружнє локалізоване повідомлення. Покрито unit- та UI-smoke тестами. |
| **Вразливі та застарілі залежності NuGet** | `ShoSho.slnx` (усі 6 проєктів, включно з транзитивними) | **Перевірено (0 вразливостей)** | `dotnet list ShoSho.slnx package --vulnerable --include-transitive` показав **0 вразливих пакетів** у всіх 6 проєктах. `--deprecated` показав 0 застарілих пакетів у production-проєктах (лише тестовий `xunit 2.5.3` у `ShoSho.Tests`, альтернатива `xunit.v3`). |

### Результати перевірки залежностей і тестів

```text
> dotnet build ShoSho.slnx -c Release -p:TreatWarningsAsErrors=true
Build succeeded. 0 Warning(s), 0 Error(s)

> dotnet test ShoSho.Tests/ShoSho.Tests.csproj -c Release --no-build
Passed! - Failed: 0, Passed: 170, Skipped: 0, Total: 170

> dotnet run --project tests/ShoSho.SqliteSmoke -c Release --no-build
PASS: SQLite migrations, reopen, CRUD, Unicode, UTC and ordering.
PASS: upgrades from original SQLite, legacy tags and reviews preserve data; nullable ratings and cascade delete.

> dotnet run --project tests/ShoSho.UiSmoke -c Release --no-build
PASS: WPF XAML, combined filters, status persistence, review insert/update, rating sort, Ukrainian tag reuse and add dialog.
PASS: detail metadata, all statuses, detached edits/cancel, validation, persistence, collection refresh and save failure.

> dotnet list ShoSho.slnx package --vulnerable --include-transitive
The given project `ShoSho.Tests` has no vulnerable packages given the current sources.
The given project `ShoSho.Core` has no vulnerable packages given the current sources.
The given project `ShoSho.Infrastructure` has no vulnerable packages given the current sources.
The given project `ShoSho.UI` has no vulnerable packages given the current sources.
The given project `ShoSho.SqliteSmoke` has no vulnerable packages given the current sources.
The given project `ShoSho.UiSmoke` has no vulnerable packages given the current sources.
```

---

## 5. Сценарій демонстрації на захисті

### Крок 1. Збірка, 170 unit-тестів і smoke-тести
```powershell
dotnet build ShoSho.slnx -c Release -p:TreatWarningsAsErrors=true
dotnet test ShoSho.Tests/ShoSho.Tests.csproj -c Release --no-build
dotnet run --project tests/ShoSho.SqliteSmoke -c Release --no-build
dotnet run --project tests/ShoSho.UiSmoke -c Release --no-build
```
Показати викладачу покриття тестами: `InputValidatorTests` (граничні значення, URL, категорії), `ImageCacheServiceTests` (SSRF, magic bytes, Content-Type, path traversal у SQLite), `CategoryStoreTests` (атомарний запис, битий JSON, ліміт 1 МБ), `MainViewModelTests` (логування і приховування технічних помилок).

### Крок 2. Аудит безпеки залежностей і статичний пошук
```powershell
dotnet list ShoSho.slnx package --vulnerable --include-transitive
Get-ChildItem -Path src -Recurse -File -Include *.cs,*.json |
  Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
  Select-String -Pattern 'FromSqlRaw|ExecuteSqlRaw|BinaryFormatter|TypeNameHandling|MD5\.|SHA1\.|Password|ApiKey|Secret|PrivateKey'
```
Єдиний очікуваний збіг — `.AddUserSecrets<App>(optional: true)` у `App.xaml.cs`.

### Крок 3. Жива демонстрація UI, обробки помилок та файлу журналу
1. Запустити застосунок: `dotnet run --project src/ShoSho.UI`.
2. **Валідація введення**:
   - Спробувати додати картку з порожньою назвою → кнопка «Зберегти» заблокована, поле підсвічене червоним.
   - Ввести `PosterUrl = http://127.0.0.1/poster.jpg` або `file:///C:/Windows/win.ini` → форма відхиляє введення зі зрозумілим повідомленням.
   - Ввести оцінку `9` або тег > 50 символів → блокування збереження з підказкою.
3. **Обробка помилок без аварійного падіння**:
   - Зіпсувати `%APPDATA%\ShoSho\categories.json` (наприклад, `{ broken`) і перезапустити застосунок → програма запускається нормально, категорії не ламають UI, а в журналі з'являється запис `[WRN] [ShoSho.UI.Services.CategoryStore] Corrupted JSON in category store file`.
4. **Показати реальний файл журналу** `%LOCALAPPDATA%\ShoSho\logs\shosho-YYYYMMDD.log`:
   ```text
   2026-12-04 00:50:12.104 +02:00 [INF] [ShoSho.UI.App] ShoSho application starting up.
   2026-12-04 00:50:12.482 +02:00 [INF] [ShoSho.UI.ViewModels.MainViewModel] Database loaded successfully. Items count: 5
   2026-12-04 00:51:03.911 +02:00 [WRN] [ShoSho.UI.Services.ImageCacheService] Rejected unsafe poster URL: http://127.0.0.1/poster.jpg
   2026-12-04 00:51:20.220 +02:00 [WRN] [ShoSho.UI.Services.CategoryStore] Corrupted JSON in category store file: C:\Users\...\AppData\Roaming\ShoSho\categories.json
   2026-12-04 00:52:01.005 +02:00 [INF] [ShoSho.UI.App] ShoSho application shutting down.
   ```
