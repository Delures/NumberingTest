# Слой Application — порты, сценарии, DTO, инфраструктура

`NumberingPlugin.Application` (`net48;net8.0`) — «гексагональная» середина: объявляет,
**что** нужно от внешнего мира (порты), и реализует сценарии, которые эти порты используют.
Зависимости: только `Domain` + `Newtonsoft.Json` (для хранения настроек).

Ключевая мысль слоя: UI и Revit не знают друг о друге. UI разговаривает с Application-сервисами,
Application — с портами, порты реализует адаптер Revit.

---

## 1. Порты (`Application/Abstractions`)

Все пять — это точки расширения/замены платформы. В тестах вместо них подставляются фейки из
`tests/.../Fakes`, в бою — реализации из `NumberingPlugin.Revit`.

### 1.1. `ICategoryRegistry`

```csharp
IReadOnlyList<CategoryDescriptor> GetAll();
CategoryDescriptor GetByKey(string key);
```

Справочник категорий, доступных для нумерации. `GetAll()` — порядок отображения в выпадающем
списке; `GetByKey` — по ключу без учёта регистра.

Реализации: `RevitCategoryRegistry` (боевая), `FakeCategoryRegistry` (тесты).
Потребитель: `NumberingSettingsService`.

### 1.2. `IRevitDocumentGateway`

```csharp
Task<DocumentStatus> GetDocumentStatusAsync(CancellationToken ct = default);
Task<CategoryLoadResult> LoadCategoryAsync(string categoryKey, CancellationToken ct = default);
Task<ApplyWithReloadResult> ApplyNumberingAsync(NumberingApplyRequest request, CancellationToken ct = default);
```

**Единственный канал** между приложением и CAD-адаптером для чтения/записи модели.
Все методы асинхронные, потому что адаптер маршалит работу в главный поток Revit через
`ExternalEvent` и возвращает `Task`, который завершится уже в Revit-потоке.

Реализации: `RevitDocumentGateway`, `FakeRevitDocumentGateway`.
Потребитель: `NumberingApplicationService` (и он же — единственный, кто вызывает шлюз).

> Имя интерфейса содержит `Revit`, хотя слой Application не должен знать про Revit.
> Исторически так сложилось; переименование в `IDocumentGateway` — безопасный рефакторинг
> (правок: интерфейс + 2 реализации + 1 потребитель + DI). См. findings.

### 1.3. `IDocumentEventsSource`

```csharp
event EventHandler<DocumentStatus>? ActiveDocumentChanged;
event EventHandler<DocumentIdentity>? DocumentClosing;
event EventHandler<IReadOnlyCollection<long>>? SelectionChanged;
```

События приложения о документах и выделении. Важно: контракт **не обещает** UI-поток —
маршалинг делает подписчик (`MainViewModel` через `UiThreadDispatcher`).

Реализации: `RevitDocumentEventsBridge` (боевая; `SelectionChanged` фактически только Revit 2023+),
`FakeDocumentEventsSource` (тесты, умеет `RaiseXxx` вручную).
Потребитель: `MainViewModel`.

### 1.4. `ISettingsRepository`

```csharp
PluginSettings Load();
void Save(PluginSettings settings);
```

Синхронное хранилище настроек: так проще вызывать из обработчиков свойств ViewModel
(файл маленький, запись — единицы миллисекунд). Политика при отсутствии/повреждении файла
определяется реализацией.

Реализации: `JsonSettingsRepository`, `InMemorySettingsRepository`.
Потребитель: `NumberingSettingsService`.

### 1.5. `IViewportPreviewService`

```csharp
Task UpdatePreviewAsync(DocumentIdentity document, ViewportPreviewScene scene, CancellationToken ct = default);
Task ClearPreviewAsync(CancellationToken ct = default);
```

Публикация 2D-сцены во вьюпорт. Принимает **идентификатор документа**, чтобы адаптер не нарисовал
сцену в чужом открытом документе (проверка ключа в `RevitPreviewViewResolver`).

Реализации: `RevitViewportPreviewService` (ставит сцену в `RevitGridPreviewServer` и планирует
`UpdateAllOpenViews`), `FakeViewportPreviewService` (счётчики вызовов).
Потребитель: `ViewportPreviewApplicationService`.

### 1.6. `IAppLogger`

```csharp
void Info(string message);
void Warning(string message);
void Error(string message, Exception? exception = null);
void Performance(string operationName, long elapsedMs, string? details = null);
```

Порт журналирования + отдельный метод для `[PERF]`-замеров (это требование к диагностике
производительности на больших моделях). `Performance` — не просто `Info`, потому что формат
строки стабилен и по нему грепают лог.

Реализации: `FileAppLogger`, `FakeAppLogger` (собирает `Errors`/`PerfLogs`).
Потребители: `NumberingApplicationService`, `ViewportPreviewApplicationService`,
`JsonSettingsRepository` (логирует ошибки I/O), адаптеры Revit.

---

## 2. Модели слоя (`Application/Models`)

Это DTO «на границе» — то, что пересекает границу порта.

| Тип | Поля | Зачем |
| :--- | :--- | :--- |
| `DocumentIdentity(Key, Title, PathName)` | ключ документа + заголовок + путь | защита «это всё ещё тот же документ» между расчётом и записью |
| `DocumentStatus(HasActiveDocument, IsSupported, UnsupportedReason, Document)` | состояние активного документа | UI показывает баннер и блокирует «Применить» |
| `CategoryLoadResult(DocumentStatus, CategoryKey, AllElements, SelectedElementIds, LoadElapsedMs)` | результат чтения категории | таблица + предпросмотр + сырое выделение (пересечение делает UI) |
| `ApplyWithReloadResult(ApplyResult, CategoryLoadResult?)` | запись + свежие данные | UI сразу видит фактические значения без второго запроса |
| `ElementWriteItem(ElementId, ElementName, NewValue)` | одна запись | имя нужно для сообщений о пропусках |
| `NumberingApplyRequest(ExpectedDocument, CategoryKey, Items)` | запрос на запись | `ExpectedDocument` — проверка «документ не сменился» |
| `PluginSettings` | `LastCategoryKey`, `ConflictResolutionMode`, `ColumnWidthMm`, `RowHeightMm`, `StartNumber`, `Categories` | то, что сохраняется между сеансами |
| `CategorySettings` | `Template` | пользовательский шаблон категории |

### 2.1. `PluginSettings` — детали

- `LastCategoryKey = "Doors"` — дефолт, если файла нет.
- `Categories : Dictionary<string, CategorySettings>` c `StringComparer.OrdinalIgnoreCase`
  (важно: JSON-десериализация создаёт обычный `Dictionary`, поэтому `JsonSettingsRepository.Load`
  **пересоздаёт** словарь с нужным компаратором — иначе `settings.Categories["rooms"]` не нашёл бы `"Rooms"`).
- `Clone()` — глубокая копия (включая словарь и `CategorySettings`), чтобы правки в UI не меняли
  «сохранённый» экземпляр до явного сохранения. Используется в `InMemorySettingsRepository`
  и как образец семантики персистентности.

`LastCategoryKey`/`ColumnWidthMm`/`RowHeightMm`/`StartNumber` валидируются при загрузке в
`JsonSettingsRepository.Load` (а не в сеттере) — так «битые» значения в файле не ломают UI,
а тихо исправляются на дефолт.

---

## 3. Сценарии (`Application/Services`)

### 3.1. `NumberingApplicationService` — главный сценарий

**Файл:** `Services/NumberingApplicationService.cs` (163 строки). Конструктор принимает
`IRevitDocumentGateway`, `ITemplateParser`, `INumberingPlanner`, `IAppLogger`.

Три публичных метода:

1. **`GetDocumentStatusAsync`** — прозрачный прокси к шлюзу (нужен, чтобы UI не работал со шлюзом напрямую).
2. **`LoadCategoryAsync(categoryKey)`** — прокси + `[PERF]`-запись:
   `LoadCategory: N ms | Category=..., Total=..., Selected=...`.
   Никакой логики поверх — чтение целиком в адаптере.
3. **`ComputePlan(...)`** — сердце UI-цикла, вызывается на каждое изменение ввода (в UI — с debounce),
   **не обращается к Revit API**, поэтому безопасен в `Task.Run`:

   ```
   isSelectionScopeActive = selectedIds.Count > 0 && !showAllOverride
   baseScope  = выделенные элементы категории ИЛИ все элементы
   visible    = ElementSearchFilter.Filter(baseScope, searchText)
   validation = _templateParser.Parse(templateText)

   если шаблон валиден:
       plan = _numberingPlanner.BuildPlan(allElements, visible, template, conflictMode, columnWidthMm, rowHeightMm, startNumber)
   иначе:
       plan = «запасной» план: все visible со статусом Unchanged и пустым PlannedValue,
              ToWriteCount = 0, UnchangedCount = visible.Count
   ```

   Зачем «запасной» план: пока пользователь печатает шаблон, таблица не должна мигать пустотой;
   ошибки шаблона показываются отдельно (`TemplateValidation`), а «Применить» блокируется.

   `selectedElementIds as HashSet<long>` — если UI уже передал `HashSet`, повторно не создаём.

   Возвращает `PlanComputationResult` (см. ниже) с `[PERF]`:
   `ComputePlan: N ms | Total=..., BaseScope=..., Visible=..., SelectionScope=...`.

4. **`ApplyPlanAsync(expectedDocument, categoryKey, plan)`** — отбирает `plan.Items`, у которых
   `ShouldWrite`, упаковывает в `ElementWriteItem` (Id, Name, PlannedValue), отправляет
   `NumberingApplyRequest` в шлюз и пишет `[PERF]` с количествами запрошенных/обновлённых/пропущенных
   и числом подавленных предупреждений.

`PlanComputationResult` (`Services/PlanComputationResult.cs`) — `TemplateValidation`, `Plan`,
`IsSelectionScopeActive`, `BaseScopeCount`, `VisibleCount`, `ComputeElapsedMs`.
`BaseScopeCount` нужен для текста «Охват: выбрано в модели (N из M)».

### 3.2. `NumberingSettingsService`

**Файл:** `Services/NumberingSettingsService.cs` (77 строк). Принимает `ICategoryRegistry`,
`ISettingsRepository`, `ITemplateParser`.

- `GetCategories()` — прокси к реестру.
- `GetCategoryOrDefault(key)` — поиск без учёта регистра; **при пустом/неизвестном ключе
  возвращает первую категорию** (`all[0]`), чтобы UI всегда имел валидный выбор.
  Обратите внимание: `all[0]` упадёт, если реестр пуст — контракт подразумевает «хотя бы одна категория».
- `LoadSettings()` / `SaveSettings()` — прокси к репозиторию.
- `GetTemplateForCategory(settings, category)` — пользовательский шаблон из
  `settings.Categories[key]`, а при пустом — `category.DefaultTemplate`.
- `ValidateTemplate(pattern)` — быстрый `_templateParser.Parse` без расчёта плана
  (используется на каждый keystroke в поле шаблона).

### 3.3. `ViewportPreviewApplicationService`

**Файл:** `Services/ViewportPreviewApplicationService.cs` (56 строк).

- `BuildPreview(plan, columnWidthMm, rowHeightMm)` → `IViewportPreviewBuilder.Build` + `[PERF]`
  (`BuildViewportPreview: N ms | Layers=..., Segments=..., Simplified=...`). Чистая математика,
  безопасна в фоне.
- `UpdatePreviewAsync(document, scene, ct)` / `ClearPreviewAsync(ct)` — прокси в `IViewportPreviewService`.

Смысл класса — отделить «построение» (Domain, CPU) от «публикации» (Revit, главный поток)
и залогировать одно и второе в одном месте.

---

## 4. Инфраструктура (`Application/Infrastructure`)

### 4.1. `FileAppLogger`

**Файл:** `Infrastructure/FileAppLogger.cs` (76 строк).

- Каталог по умолчанию: `%LocalAppData%\NumberingPlugin\logs` (`GetDefaultDirectory`).
- Файл: `numbering-yyyyMMdd.log` (один на день), формат строки:
  `[yyyy-MM-dd HH:mm:ss.fff] [LEVEL] сообщение`, исключение — следующим `AppendLine`.
- `Performance` → `[PERF] Операция: N ms | детали`.
- Потокобезопасность: `lock (_sync)` вокруг записи (единственный экземпляр — синглтон в DI).
- **Любая ошибка записи проглатывается** (`catch { }`): логирование не должно ломать плагин.
  Обратная сторона — молчаливая потеря логов при проблемах с диском/правами.
- `Directory.CreateDirectory` вызывается **на каждую запись** (просто, но лишний syscall; можно
  кэшировать флаг «каталог создан»).

### 4.2. `JsonSettingsRepository`

**Файл:** `Infrastructure/JsonSettingsRepository.cs` (150 строк). `ISettingsRepository`.

- Путь по умолчанию: `%AppData%\NumberingPlugin\settings.json`.
- Сериализация: `Newtonsoft.Json`, `Formatting.Indented`, `StringEnumConverter`
  (в файле `"SkipConflictingElements"` вместо `0` — файл читаем глазами и переживает
  перестановку значений enum).
- Почему Newtonsoft, а не `System.Text.Json`: на `net48` в общем `AppDomain` Revit 2021–2024
  конфликтуют версии `System.Text.Json`/`System.Memory` — Newtonsoft 13 не тянет таких зависимостей.
- `Load()`:
  - нет файла / пусто / `null` после десериализации → `new PluginSettings()`;
  - словарь категорий пересоздаётся с `OrdinalIgnoreCase`;
  - `ColumnWidthMm < 1` → 1000; `RowHeightMm < 1` → 500; `StartNumber < 1` → 1;
  - исключение → лог `Error`, `TryBackupCorruptFile()` (копия `settings.json.corrupt.<ts>.bak`),
    возврат дефолтов. То есть плагин **никогда не падает** из-за настроек.
- `Save()`:
  - создаёт каталог, пишет `settings.json.tmp`;
  - `NET5_0_OR_GREATER` → `File.Move(tmp, target, overwrite: true)` (атомарная замена);
    `net48` → `File.Copy(tmp, target, overwrite)` + `File.Delete(tmp)` (не атомарно, см. findings);
  - исключения логируются и не пробрасываются.
- `lock (_sync)` на `Load`/`Save` защищает от гонки «сохранение из UI-потока» и «загрузка».

---

## 5. Кто кого вызывает (карта зависимостей Application)

```text
NumberingApplicationService
 ├─ IRevitDocumentGateway        → RevitDocumentGateway
 ├─ ITemplateParser             → NumberingTemplateParser (Domain)
 ├─ INumberingPlanner           → NumberingPlanner (Domain)
 ├─ ElementSearchFilter         (Domain, static)
 └─ IAppLogger                  → FileAppLogger

NumberingSettingsService
 ├─ ICategoryRegistry           → RevitCategoryRegistry
 ├─ ISettingsRepository         → JsonSettingsRepository
 └─ ITemplateParser             → NumberingTemplateParser

ViewportPreviewApplicationService
 ├─ IViewportPreviewBuilder     → ViewportPreviewBuilder (Domain)
 ├─ IViewportPreviewService     → RevitViewportPreviewService
 └─ IAppLogger
```

Все три сервиса — синглтоны в DI (`PluginHost.Start`), потому что состояние у них отсутствует,
а зависимости (логгер, репозиторий, очередь ExternalEvent) — тоже синглтоны.

---

## 6. Замечания по слою (кратко, полностью — в findings)

1. `IRevitDocumentGateway` назван платформенно-зависимо, хотя лежит в Application.
2. `NumberingSettingsService.GetCategoryOrDefault` предполагает непустой реестр (`all[0]`).
3. `ComputePlan` строит запасной план при невалидном шаблоне — это правильно для UX, но
   `UnchangedCount` в нём равен `VisibleCount`, что формально «врёт» о состоянии элементов.
   На UI это не влияет (кнопка заблокирована), но значение нельзя использовать в отчётах.
4. `Save()` настроек вызывается из ViewModel на каждый keystroke — слой Application к этому
   не причастен, но именно репозиторий делает запись файла на каждое изменение (см. findings).