# Журналювання, обробка помилок і безпека (Завдання №9)

Документ узагальнює архітектуру журналювання, стратегію обробки помилок і валідації, результати базового аудиту безпеки WPF-застосунку **ShoSho** (.NET 10, EF Core + SQLite, MVVM) та сценарій демонстрації на захисті.

---

## 1. Архітектура журналювання та рівні логів

Журналювання в ShoSho побудоване навколо стандартної абстракції `Microsoft.Extensions.Logging` (`ILogger` / `ILogger<T>`), що дозволяє ізолювати бізнес-логіку та сервіси від конкретного провайдера запису (файловий журнал у `%LocalAppData%\ShoSho\logs\`, Debug/Console output тощо) та зручно тестувати фіксацію подій через підставні реалізації `ILogger`.

### Принципи журналювання
- **Структуровані шаблони повідомлень**: параметри передаються як іменовані властивості (`{Url}`, `{StatusCode}`, `{ContentType}`, `{ContentLength}`, `{MaxBytes}`), а не через інтерполяцію рядків.
- **Відсутність «німих» збоїв**: у `ImageCacheService.GetLocalPosterAsync(string webUrl, ILogger? logger = null)` прибрано порожній блок `catch`; кожен очікуваний тип винятку та кожна відмова валідації фіксується з контекстом.
- **Захист конфіденційності в логах**: у журнал не записуються секрети, паролі чи персональні дані — лише технічний контекст операції (URL, код HTTP-відповіді, розмір, тип винятку).

### Використання рівнів логів

| Рівень | Призначення у ShoSho | Приклади подій |
| --- | --- | --- |
| `Debug` / `Trace` | Діагностика під час розробки | Попадання в кеш обкладинок, деталі фільтрації та сортування |
| `Information` | Нормальний життєвий цикл застосунку | Запуск `App`, застосування міграцій SQLite, успішне створення/оновлення/видалення медіазапису |
| `Warning` | Відновлювані збої та спрацювання захисних обмежень | Відхилення небезпечного URL (SSRF), заборонений `Content-Type`, перевищення ліміту 5 МБ, невалідні magic bytes, `HttpRequestException`, `TaskCanceledException`, `IOException`, `UnauthorizedAccessException` у `ImageCacheService` |
| `Error` | Помилки виконання користувацьких операцій | Збій збереження/читання у SQLite (`DbUpdateException`, `SqliteException`), помилка запису `categories.json` |
| `Critical` | Необроблені фатальні збої застосунку | Глобальні винятки `DispatcherUnhandledException` / `AppDomain.UnhandledException`, неможливість ініціалізувати БД під час запуску |

---

## 2. Стратегія обробки помилок і валідації

### Багаторівнева валідація даних
1. **Рівень UI (форми введення)**:
   - `AddItemWindow`: обов'язковість поля «Назва», перевірка діапазону оцінки `1–5` для завершених записів, обмеження довжини кожного тегу до 50 символів.
   - `ItemDetailsViewModel`: перевірка довжини назви (до 255 символів), опису та відгуку (до 2000 символів), `PosterUrl` (до 1000 символів), оцінки `1–5`, довжини тегів (до 50 символів), а також блокування повторного збереження/видалення (`IsSaving`).
   - `CreateCategoryWindow`: заборона порожніх і дублюючих назв категорій (без урахування регістру).
2. **Доменний рівень (`ShoSho.Core`)**:
   - `ReviewRules.ValidateChange(...)`: інваріанти оцінки (`1–5`), довжини відгуку (`≤ 2000`) та заборона зміни оцінки/відгуку для незавершеного медіа (`Status != "Вже всьо"`).
   - `MainViewModel.ResolveTagsAsync(...)`: нормалізація, дедуплікація та перевірка довжини тегів.
3. **Рівень інфраструктури та БД (`ShoSho.Infrastructure`)**:
   - Обмеження EF Core у `ShoShoDbContext.OnModelCreating` (`IsRequired`, `HasMaxLength`, унікальний індекс на `Tags.Name`, каскадне видалення `Review`).
   - Захист від Path Traversal у `ShoShoDbContext.Configure(...)`: будь-який відносний шлях `DataSource` перевіряється після `Path.GetFullPath(rawDataSource, dataDirectory)`, і при виході за межі `%LocalAppData%\ShoSho\` викидається `ArgumentException`.
4. **Рівень зовнішніх ресурсів (`ImageCacheService`)**:
   - Валідація схеми й хоста URL (`IsSafeImageUrl`), перевірка редиректів (до 3 переходів із повторною валідацією `Location`), контроль `Content-Type`, жорсткий ліміт 5 МБ (за заголовком `Content-Length` і під час потокового читання) та перевірка сигнатур файлу (`IsValidImageHeader`).

### Стратегія обробки винятків
- **Конкретні винятки замість глухих `catch`**: у `ImageCacheService` окремо перехоплюються `HttpRequestException`, `TaskCanceledException`, `IOException` і `UnauthorizedAccessException`, логуються як `Warning` і повертається `null` (м'яка деградація UI до placeholder-обкладинки без аварійного завершення).
- **Відокремлення технічних деталей від повідомлень користувачу**: повна інформація про виняток (повідомлення, `InnerException`, стек викликів) має потрапляти виключно в журнал (`ILogger`), тоді як у UI (`StatusMessage` / `ErrorMessage`) користувач має бачити зрозуміле локалізоване повідомлення без сирих `ex.Message`. У поточній версії `MainViewModel` і `ItemDetailsViewModel` ще містять прямий вивід `ex.Message` (зафіксовано в аудиті нижче для виправлення в межах частини обробки помилок UI).

---

## 3. Аудит безпеки проєкту

### Таблиця перевірених ризиків

| Перевірений ризик безпеки | Де перевірено | Статус | Виконані заходи / Рекомендації |
| --- | --- | --- | --- |
| **SSRF** (звернення до локальних файлів, `localhost`, приватних/link-local мереж, cloud metadata) | `src/ShoSho.UI/Services/ImageCacheService.cs` | **Усунено** | Реалізовано `IsSafeImageUrl(string? url)`: дозволено лише абсолютні `http://` та `https://`; заборонено `file://`, `ftp://`, `javascript:`, `data:` тощо; заблоковано `localhost`, `*.localhost`, `*.local`, loopback (`127.0.0.0/8`, `::1`, IPv4-mapped `::ffff:127.0.0.1`), `0.0.0.0/8`, приватні й link-local діапазони (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `169.254.0.0/16`, `100.64.0.0/10`, `fc00::/7`, `fe80::/10`, multicast/reserved). Вимкнено `AllowAutoRedirect` і додано перевірку кожного редиректу (макс. 3). Покрито unit-тестами. |
| **DoS при завантаженні обкладинок** (вичерпання ОЗП або диска великими/нескінченними відповідями) | `src/ShoSho.UI/Services/ImageCacheService.cs` | **Усунено** | Замінено `GetByteArrayAsync` на `GetAsync(uri, HttpCompletionOption.ResponseHeadersRead)`. Додано перевірку `Content-Length > 5 МБ` до читання тіла та потокове читання у буфер із жорстким лімітом `MaxImageSizeBytes = 5 * 1024 * 1024` (5 МБ) і таймаутом `HttpClient` 10 с. |
| **Підміна типу файлу** (збереження HTML/скриптів/EXE під виглядом `.jpg`) | `src/ShoSho.UI/Services/ImageCacheService.cs` | **Усунено** | Додано перевірку HTTP-заголовка `Content-Type` (`IsAllowedContentType`: лише `image/jpeg`, `image/png`, `image/webp`, `image/gif`) та перевірку magic bytes перед записом на диск (`IsValidImageHeader`: JPEG `FF D8 FF`, PNG `89 50 4E 47`, WEBP `RIFF....WEBP`, GIF `GIF8`). Файл не записується на диск до проходження всіх перевірок. Покрито unit-тестами (включно з текстом та EXE-заголовком `MZ`). |
| **Застарілий алгоритм хешування MD5 → SHA256** | `src/ShoSho.UI/Services/ImageCacheService.cs` | **Усунено** | Замінено `MD5.HashData` на `SHA256.HashData` для генерації імені файлу в кеші. Повторний пошук по `src/` підтвердив 0 залишкових згадок `MD5` та `SHA1`. |
| **SQL-ін'єкції** (сирі SQL-запити) | Увесь `src/` (`ShoSho.Core`, `ShoSho.Infrastructure`, `ShoSho.UI`) | **Перевірено (ризик не виявлено)** | Статичний пошук `FromSqlRaw`, `ExecuteSqlRaw`, `FromSql`, `ExecuteSql` по `src/` дав **0 збігів**. Усі runtime-запити виконуються через параметризований EF Core LINQ. Єдині виклики `migrationBuilder.Sql(...)` містяться у файлах міграцій EF Core і використовують статичний DDL/DML без користувацького вводу. |
| **Path Traversal у шляху до БД SQLite** (`../../evil.db`) | `src/ShoSho.Infrastructure/Data/ShoShoDbContext.cs` | **Усунено** | У `ShoShoDbContext.Configure(...)` для всіх неповних (відносних) шляхів (`!Path.IsPathFullyQualified(rawDataSource)`) перевіряється, що `Path.GetFullPath(rawDataSource, dataDirectory)` починається з нормалізованого `dataDirectory` із кінцевим роздільником каталогу (`\` — захист також від префіксного обходу на кшталт `../ShoShoEvil/evil.db`). При спробі виходу викидається `ArgumentException` ще до виклику `Directory.CreateDirectory`. Збережено сумісність із `:memory:` та абсолютними шляхами у `%TEMP%` (`ShoSho.SqliteSmoke`). Покрито unit-тестами. |
| **Секрети в коді та небезпечна десеріалізація** | Увесь `src/` (`appsettings.json`, `CategoryStore.cs`, `.cs`/`.xaml`/`.json`) | **Перевірено (ризик не виявлено)** | Пошук `BinaryFormatter`, `TypeNameHandling`, `SoapFormatter`, `NetDataContractSerializer` у `src/` дав **0 збігів**; `CategoryStore` використовує безпечний `System.Text.Json.JsonSerializer` зі строго типізованим `List<CustomCategory>`. Пошук захардкоджених `Password`, `Secret`, `ApiKey`, `Token`, `PrivateKey`, `Bearer` у `src/` дав **0 збігів** (`appsettings.json` містить лише локальний рядок `Data Source=shosho.db`). |
| **Вразливості та застарілі залежності NuGet** | `ShoSho.slnx` (усі 6 проєктів, включно з транзитивними пакетами) | **Перевірено (0 вразливостей; 1 застарілий тест-пакет)** | Команда `dotnet list ShoSho.slnx package --vulnerable --include-transitive` показала **0 вразливих пакетів**. Команда `dotnet list ShoSho.slnx package --deprecated` показала 0 застарілих пакетів у production-проєктах і 1 застарілий тестовий пакет `xunit 2.5.3` у `ShoSho.Tests` (рекомендація на майбутнє: оновити тестовий стек до `xunit.v3` окремим завданням). Повний вивід наведено нижче. |
| **Витік `ex.Message` / `InnerException` у UI** | `src/ShoSho.UI/ViewModels/MainViewModel.cs` (рядки 197, 251, 335, 389, 416, 546, 601), `src/ShoSho.UI/ViewModels/ItemDetailsViewModel.cs` (рядки 112, 141) | **Виявлено (до виправлення в модулі UI error-handling)** | У `ImageCacheService` витоку технічних винятків у UI немає (помилки логуються в `ILogger` як `Warning`). У 7 блоках `catch` у `MainViewModel` і 2 блоках у `ItemDetailsViewModel` наразі відображається сирий `ex.Message` / `ex.InnerException?.Message`. Рекомендовано в паралельній частині завдання №9 (модуль UI/ViewModel) замінити їх на дружні повідомлення для користувача з логуванням повної інформації про виняток через `ILogger`. |

### Реальний вивід перевірки NuGet-пакетів

#### 1) Перевірка вразливих пакетів (включно з транзитивними)
```text
> dotnet list ShoSho.slnx package --vulnerable --include-transitive
  Determining projects to restore...
  All projects are up-to-date for restore.

The following sources were used:
   https://api.nuget.org/v3/index.json
   C:\Program Files (x86)\Microsoft SDKs\NuGetPackages\

The given project `ShoSho.Tests` has no vulnerable packages given the current sources.
The given project `ShoSho.Core` has no vulnerable packages given the current sources.
The given project `ShoSho.Infrastructure` has no vulnerable packages given the current sources.
The given project `ShoSho.UI` has no vulnerable packages given the current sources.
The given project `ShoSho.SqliteSmoke` has no vulnerable packages given the current sources.
The given project `ShoSho.UiSmoke` has no vulnerable packages given the current sources.
```

#### 2) Перевірка застарілих пакетів
```text
> dotnet list ShoSho.slnx package --deprecated
  Determining projects to restore...
  All projects are up-to-date for restore.

The following sources were used:
   https://api.nuget.org/v3/index.json
   C:\Program Files (x86)\Microsoft SDKs\NuGetPackages\

Project `ShoSho.Tests` has the following deprecated packages
   [net10.0-windows]: 
   Top-level Package      Requested   Resolved   Reason(s)   Alternative      
   > xunit                2.5.3       2.5.3      Legacy      xunit.v3 >= 0.0.0

The given project `ShoSho.Core` has no deprecated packages given the current sources.
The given project `ShoSho.Infrastructure` has no deprecated packages given the current sources.
The given project `ShoSho.UI` has no deprecated packages given the current sources.
The given project `ShoSho.SqliteSmoke` has no deprecated packages given the current sources.
The given project `ShoSho.UiSmoke` has no deprecated packages given the current sources.
```

---

## 4. Сценарій демонстрації на захисті

Нижче наведено послідовність кроків для швидкої та наочної демонстрації викладачу на захисті завдання №9.

### Крок 1. Збірка без попереджень і запуск автоматичних тестів
```powershell
dotnet build ShoSho.slnx -c Release -p:TreatWarningsAsErrors=true
dotnet test ShoSho.Tests/ShoSho.Tests.csproj -c Release --no-build --verbosity normal
dotnet run --project tests/ShoSho.SqliteSmoke -c Release --no-build
```
**Що показати викладачу:**
- `0 Warning(s), 0 Error(s)` при `TreatWarningsAsErrors=true`.
- Успішне проходження тестів `ImageCacheServiceTests`:
  - дозволені публічні `http://`/`https://` URL vs відхилені `file:///`, `ftp://`, `javascript:`, `localhost`, `*.local`, `127.0.0.1`, `::1`, `10.x`, `172.16–31.x`, `192.168.x`, `169.254.169.254`, `fc00::/7`, `fe80::/10`;
  - валідація magic bytes (`JPEG`, `PNG`, `WEBP`, `GIF`) vs відхилення тексту й `MZ` (EXE);
  - запис події рівня `Warning` у `ILogger` при передачі небезпечного URL;
  - блокування path traversal (`../../evil.db`, `../ShoShoEvil/evil.db`, `\evil.db`) у `ShoShoDbContext.Configure` при збереженні роботи `:memory:` та `ShoSho.SqliteSmoke`.

### Крок 2. Демонстрація аудиту залежностей і статичної перевірки коду
```powershell
dotnet list ShoSho.slnx package --vulnerable --include-transitive
dotnet list ShoSho.slnx package --deprecated
```
Перевірка відсутності сирого SQL, `BinaryFormatter`, `MD5` та захардкоджених секретів у `src/`:
```powershell
Get-ChildItem -Path src -Recurse -File -Include *.cs,*.json |
  Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
  Select-String -Pattern 'FromSqlRaw|ExecuteSqlRaw|BinaryFormatter|TypeNameHandling|MD5\.|Password|ApiKey|Secret'
```

### Крок 3. Демонстрація поведінки в UI та прикладів логів
1. **Валідація форм у UI**:
   - Відкрити вікно додавання картки (`AddItemWindow`), залишити «Назва» порожньою → кнопка «Зберегти» неактивна, поле підсвічується червоним.
   - Обрати статус «Вже всьо» і ввести оцінку `9` → з'являється повідомлення «Оцінка має бути цілим числом від 1 до 5.».
   - У вікні деталей (`ItemDetailsWindow`) ввести тег довший за 50 символів → блокування збереження з повідомленням «Тег має містити до 50 символів.».
2. **Безпечне кешування обкладинок і приклади записів у журналі**:
   - При спробі зберегти картку з небезпечним URL (наприклад, `http://127.0.0.1/poster.jpg` або `file:///C:/Windows/win.ini`) застосунок не падає і не виконує запит до внутрішніх ресурсів, а кеш-сервіс фіксує подію:
     ```text
     warn: ShoSho.UI.Services.ImageCacheService[0]
           Rejected unsafe poster URL: http://127.0.0.1/poster.jpg
     ```
   - При спробі завантажити URL, що повертає HTML/EXE або файл понад 5 МБ, сервіс відхиляє відповідь без збереження на диск і записує:
     ```text
     warn: ShoSho.UI.Services.ImageCacheService[0]
           Rejected poster with disallowed Content-Type 'text/html' from https://example.com/fake.jpg
     warn: ShoSho.UI.Services.ImageCacheService[0]
           Rejected poster with invalid image magic bytes from https://example.com/spoofed.jpg
     warn: ShoSho.UI.Services.ImageCacheService[0]
           Aborted poster download exceeding max size (5242880 bytes) from https://example.com/huge.jpg
     ```
   - Для валідної обкладинки показати каталог `%LocalAppData%\ShoSho\Cache`: ім'я кешованого файлу має довжину 64 hex-символи (SHA-256 замість 32-символьного MD5).
