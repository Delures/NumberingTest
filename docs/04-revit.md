# Слой Revit — адаптер, composition root, DirectContext3D

`NumberingPlugin.Revit` — единственный проект, знающий `Autodesk.Revit.*`, WPF, DI и все остальные
слои. Целевой TFM задаётся конфигурацией (`net48` для 2021–2024, `net8.0-windows` для 2025).

Две задачи слоя:

1. **Адаптер**: реализовать пять Application-портов поверх Revit API.
2. **Composition root**: собрать DI-контейнер, поднять `ExternalEvent`, зарегистрировать
   DirectContext3D-сервер, владеть окном и его жизненным циклом.

---

## 1. Точка входа и композиция

### 1.1. `App : IExternalApplication` (120 строк)

**Файл:** `App.cs`.

`OnStartup(UIControlledApplication)`:

1. `#if NETFRAMEWORK` → `AssemblyResolver.Register()` (подгрузка NuGet-зависимостей плагина
   в общий AppDomain Revit 2021–2024).
2. `PluginHost.Start(application)` — DI + ExternalEvent + DirectContext3D + подписка на события.
3. Найти или создать панель ленты `"Нумерация"` (`GetOrCreateRibbonPanel`, поиск без учёта регистра).
4. `PushButtonData("OpenNumberingWindow", "Нумерация\nэлементов", assemblyPath, typeof(OpenNumberingCommand).FullName)`.
5. Иконка рисуется кодом (`CreateBadgeIcon(16/32)`): синий скруглённый квадрат с `#1` —
   без PNG-ресурсов, чтобы не плодить файлы под версии Revit.
6. Любая ошибка → `TaskDialog.Show` + `Result.Failed` (Revit отключит плагин, но не упадёт).

`OnShutdown` → `PluginHost.Stop()` + `AssemblyResolver.Unregister()`.

> Почему `App` тонкий: вся логика жизненного цикла в `PluginHost`, чтобы её можно было
> тестировать/переиспользовать и чтобы `OnStartup` оставался читаемым.

### 1.2. `PluginHost : IDisposable` (165 строк) — composition root

**Файл:** `DependencyInjection/PluginHost.cs`. `internal sealed`, статический `Instance`.

`Start(UIControlledApplication)`:

| Регистрация | Время жизни |
| :--- | :--- |
| `ITemplateParser → NumberingTemplateParser` | Singleton |
| `ISpatialSorter → SpatialGridSorter` | Singleton |
| `INumberingPlanner → NumberingPlanner` | Singleton |
| `IViewportPreviewBuilder → ViewportPreviewBuilder` | Singleton |
| `IAppLogger → new FileAppLogger()` | Singleton (фабрика) |
| `ISettingsRepository → new JsonSettingsRepository(logger)` | Singleton (фабрика) |
| `NumberingSettingsService`, `ViewportPreviewApplicationService`, `NumberingApplicationService` | Singleton |
| `RevitCategoryRegistry` + `ICategoryRegistry → тот же экземпляр` | Singleton |
| `RevitDocumentReader`, `RevitDocumentWriter` | Singleton |
| `RevitExternalEventQueue` | Singleton |
| `IRevitDocumentGateway → RevitDocumentGateway` | Singleton |
| `RevitGridPreviewServer` | Singleton |
| `IViewportPreviewService → RevitViewportPreviewService` | Singleton |
| `RevitDocumentEventsBridge` + `IDocumentEventsSource → тот же экземпляр` | Singleton |
| `MainViewModel`, `MainWindow` | Singleton |

`ICategoryRegistry` и `IDocumentEventsSource` регистрируются **фабрикой на тот же экземпляр**,
потому что конкретные классы нужны хосту напрямую (`GetRequiredService<RevitDocumentEventsBridge>()`),
а остальные зависят от интерфейса. Иначе получилось бы два разных объекта. Отдельно хост сам создаёт `StaDispatcherThread` (не через
DI) — выделенный STA-поток, на котором живёт окно.

После `BuildServiceProvider()`:

1. `_eventQueue.Initialize()` — `ExternalEvent.Create(this)` **строго** в `OnStartup`.
2. `_gridPreviewServer.Register()` — регистрация в `DirectContext3DService`.
3. `_eventsBridge.Attach(uiControlledApp)` — подписка на события Revit.
4. `logger.Info("NumberingPlugin запущен.")`.

`ShowOrActivateWindow(UIApplication)`:

- HWND Revit (`uiApp.MainWindowHandle`) читается в главном потоке Revit;
- создание/показ окна выполняется в выделенном STA-потоке (`StaDispatcherThread`), где живёт `MainWindow`;
- `new WindowInteropHelper(window) { Owner = ownerHandle }` — окно всегда поверх Revit и не теряется
  при переключении приложений;
- снять `Minimized`, `Show()`, `RefreshOnActivate()` (перечитать модель), `Activate()`.

`Dispose()` (вызывается из `Stop()` при выходе Revit):

1. в UI-потоке: `_window.AllowClose = true; _window.Close()` (иначе `OnClosing` снова спрячет окно);
2. `_eventsBridge.Detach()`;
3. `_gridPreviewServer.Clear()`, `Unregister()`, `Dispose()`;
4. `_eventQueue.Dispose()`;
5. `_uiThread.Dispose()` — остановка `Dispatcher` и `Join` фонового UI-потока;
6. `_serviceProvider.Dispose()` — тут диспозятся синглтоны, включая `MainViewModel`.

> Порядок важен: сначала окно/события (UI перестаёт дёргать Revit), потом графика,
> потом очередь, потом контейнер.

### 1.3. `OpenNumberingCommand : IExternalCommand`

**Файл:** `Commands/OpenNumberingCommand.cs`.
`[Transaction(TransactionMode.Manual)]`, `[Regeneration(RegenerationOption.Manual)]` —
команда **не** модифицирует модель: запись идёт позже через `ExternalEvent` + транзакцию.
Если `PluginHost.Instance is null` (сбой `OnStartup`) — `Result.Failed` с сообщением.
Исключения логируются через `GetLogger()`.

---

## 2. Категории

### 2.1. `RevitCategoryDefinition` (record, internal)

`RevitCategoryDefinition(Key, DisplayName, BuiltInCategory, TargetParameter,
TargetParameterDisplayName, DefaultTemplate, LocationStrategy, ElementFilter = null)`.

Всё, что нужно Reader/Writer/UI по одной категории. `ElementFilter` — декларативный предикат
поверх `FilteredElementCollector` (например, «только размещённые и замкнутые помещения»).

### 2.2. `RevitCategoryRegistry`

**Файл:** `Categories/RevitCategoryRegistry.cs`. `ICategoryRegistry`.

`Definitions` — статический массив из четырёх записей:

| Key | DisplayName | BuiltInCategory | Параметр | Шаблон | Стратегия | Фильтр |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `Walls` | Стены | `OST_Walls` | `ALL_MODEL_MARK` | `С-{Уровень}-{N:3}` | `CurveMidpoint` | — |
| `Doors` | Двери | `OST_Doors` | `ALL_MODEL_MARK` | `Д-{Уровень}-{N:3}` | `Point` | — |
| `Windows` | Окна | `OST_Windows` | `ALL_MODEL_MARK` | `ОК-{Уровень}-{N:3}` | `Point` | — |
| `Rooms` | Помещения | `OST_Rooms` | `ROOM_NUMBER` | `{Уровень}.{N:2}` | `Point` | `IsPlacedAndEnclosedRoom` |

`IsPlacedAndEnclosedRoom`: `room.Location != null && room.LevelId != InvalidElementId && room.Area > 1e-6`.
Отсекает неразмещённые/незамкнутые/избыточные Room-заглушки.

`Descriptors` — доменные `CategoryDescriptor`, построенные из `Definitions` **один раз**
(static readonly) — UI не платит за маппинг.

`GetDefinition(key)` — поиск без учёта регистра, **неизвестный ключ → первое определение**
(стены). Это компромисс: никогда не бросаем, но опечатка в ключе приведёт к работе с чужой
категорией (см. findings).

Добавление категории = одна запись в `Definitions` (README это подчёркивает и это правда:
Domain/Application/UI/настройки менять не нужно).

### 2.3. `LocationExtractionStrategy` (enum, internal)

`Point` (двери/окна/помещения), `CurveMidpoint` (стены), `BoundingBoxCenter` (универсальный
фолбэк, как стратегия не используется ни одной категорией), `CurveTopLeft` (опциональная,
через `SpatialPointSelector`).

---

## 3. Совместимость версий

### 3.1. `RevitApiExtensions` (static, internal)

**Файл:** `Compatibility/RevitApiExtensions.cs`. Скрывает разные API 2021–2025 за `#if`:

| Метод | `REVIT2024_OR_GREATER` | иначе |
| :--- | :--- | :--- |
| `GetIdValue(ElementId)` | `elementId.Value` (long) | `elementId.IntegerValue` (int) |
| `ToElementId(long)` | `new ElementId(id)` | `new ElementId(checked((int)id))` |
| `GetDocumentKey(Document)` | `CreationGUID.ToString("N")` | `$"{ProjectInformation.UniqueId}|{PathName}|{Title}"` |

`GetDocumentKey` — фундамент защиты «документ не сменился»: ключ сравнивается в
`RevitDocumentWriter.TryValidateTargetDocument` и в `RevitPreviewViewResolver`.

Почему для 2021–2023 композит: `CreationGUID` появился в API 2024; `ProjectInformation.UniqueId`
уникален для проекта, путь и заголовок добавляют различимость для локальных копий/несохранённых
документов.

### 3.2. `AssemblyResolver` (только `net48`)

`AppDomain.AssemblyResolve` один раз (`Interlocked.Exchange`), ищет запрошенную сборку по имени
в каталоге плагина и `Assembly.LoadFrom`. Нужен, потому что Revit 2021–2024 грузит плагины
в общий AppDomain и не делает probing рядом с DLL плагина. Ошибки `LoadFrom` → `null`
(стандартный поиск продолжается).

---

## 4. Поток Revit → Task: `RevitExternalEventQueue`

**Файл:** `Services/RevitExternalEventQueue.cs` (114 строк). `IExternalEventHandler, IDisposable`.

Проблема: UI-поток не имеет права трогать Revit API, а Revit API доступен только в своём главном
потоке. Решение — `ExternalEvent` + очередь делегатов.

- `Initialize()` — `ExternalEvent.Create(this)` один раз (в `OnStartup`).
- `RunAsync<T>(Func<UIApplication, T> work, ct)`:
  1. если очередь остановлена/не инициализирована → `Task.FromException`;
  2. если токен уже отменён → `Task.FromCanceled`;
  3. `TaskCompletionSource<T>(RunContinuationsAsynchronously)` — **обязательно**, иначе продолжения
     вызывающей стороны выполнились бы синхронно внутри Revit-потока (дедлок/залипание UI);
  4. `_queue.Enqueue(...)`: повторная проверка `ct`, вызов `work`, `TrySetResult/TrySetException`;
  5. `_externalEvent.Raise()`; если `ExternalEventRequest.Denied` (выход из Revit/модальная
     блокировка) → `TrySetException(InvalidOperationException)`;
  6. возврат `tcs.Task`.
- `Execute(UIApplication)` — Revit вызывает в главном потоке: выгребает **всю** очередь и исполняет;
  исключение одной задачи логируется и не прерывает остальные.
- `GetName()` — `"NumberingPluginExternalEventHandler"` (видно в диагностике Revit).
- `Dispose()` — флаг, очистка очереди, `Dispose` ExternalEvent.

Отмена «двойная»: до постановки в очередь и в момент исполнения. Это компенсирует то, что
`ExternalEvent` не умеет отменять уже поднятый запрос.

---

## 5. Реализация портов чтения/записи

### 5.1. `RevitDocumentGateway`

**Файл:** `Services/RevitDocumentGateway.cs` (39 строк). Тонкий фасад:

```csharp
GetDocumentStatusAsync → _eventQueue.RunAsync(uiApp => _reader.GetDocumentStatus(uiApp), ct)
LoadCategoryAsync      → _eventQueue.RunAsync(uiApp => _reader.ReadCategory(uiApp, key), ct)
ApplyNumberingAsync    → _eventQueue.RunAsync(uiApp => _writer.Apply(uiApp, request), ct)
```

Никакой логики — только маршалинг в главный поток. Именно сюда «приходит» асинхронность,
которую видит Application/UI.

### 5.2. `RevitDocumentReader` (262 строки)

Все методы — только из главного потока (через очередь).

**`GetDocumentStatus(Document?)`** — три исхода:

| Ситуация | `HasActiveDocument` | `IsSupported` | `UnsupportedReason` |
| :--- | :--- | :--- | :--- |
| документа нет | false | false | «Откройте проект Revit (.rvt)…» |
| `.rfa` | true | false | «Редактирование семейств (.rfa) не поддерживается…» |
| `IsReadOnly` | true | false | «Документ открыт только для чтения…» |
| ок | true | true | null |

**`ReadCategory(UIApplication, categoryKey)`**:

1. `Stopwatch` (для `[PERF]`), проверка статуса; если документ не поддержан → пустой результат
   с этим статусом (важно: UI получает и причину).
2. `BuildLevelCache(doc)` — один `FilteredElementCollector(Level)` → `Dictionary<long, (Name, ElevationMm)>`.
   Кэш на одно чтение, чтобы уровень каждого элемента искался словарём, а не запросом к Revit.
3. Коллектор `OfCategory(...).WhereElementIsNotElementType()`.
4. Для каждого элемента:
   - применить `catDef.ElementFilter` (если есть);
   - `Id`, имя (`ResolveElementName`: у `Room` — `ROOM_NAME`, иначе `Element.Name`, при пустом
     `"Элемент #id"`);
   - уровень (`ResolveLevel`, см. ниже);
   - `CurrentValue = param.AsString() ?? ""`;
   - `IsParameterReadOnly` + причина: параметра нет / `IsReadOnly`;
   - `Position` и `VisualCenter` через `RevitElementLocationExtractor`;
   - собрать `ElementSnapshot`.
5. Сырое выделение `uiDoc.Selection.GetElementIds()` → `List<long>` **без фильтра по категории**
   (пересечение делает `SelectionScopeTracker` — так UI может отличить «выбрано чужое»).
6. Вернуть `CategoryLoadResult` с `LoadElapsedMs`.

**`ResolveLevel`** — цепочка фолбэков:

```text
Element.LevelId
  → WALL_BASE_CONSTRAINT
  → FAMILY_LEVEL_PARAM
  → INSTANCE_REFERENCE_LEVEL_PARAM
  → SCHEDULE_LEVEL_PARAM
  → (FamilyInstance) Host.LevelId
  → (null, null, null)
```

Найденный Id ищется в кэше уровней; если Id валиден, но уровня нет в кэше — тоже `null`
(не подставляем «угаданную» отметку).

**Ограничения, которые надо знать:**

- `CurrentValue` читается только как `AsString()`. Целевые параметры (`Mark`, `Room Number`) —
  строковые, но если кто-то добавит категорию с числовым/ElementId-параметром, значение будет
  пустым. Расширение — по `StorageType`.
- `WhereElementIsNotElementType` включает и неразмещённые Room-заглушки, но их отсекает
  `ElementFilter` категории.

### 5.3. `RevitElementLocationExtractor` (static, 170 строк)

**`TryGetPositionMm(element, strategy)`**:

- неразмещённое помещение (`Location == null` и категория `OST_Rooms`) → `null` сразу;
- `CurveTopLeft` → сначала «верхняя левая» точка кривой, иначе `LocationPoint` → bbox;
- `CurveMidpoint` → середина кривой → `LocationPoint` → bbox;
- `Point` → `LocationPoint` → середина кривой → bbox;
- иначе → bbox → `LocationPoint` → середина кривой;
- результат валидируется на `NaN/Infinity` (Revit возвращает их для некоторых неразмещённых).

Вспомогательные:

- `TryGetCurveTopLeftMm` — `Line`: выбор из двух концов через `SpatialPointSelector`;
  прочие кривые: `Tessellate()` → все точки → `SelectTopLeft`; несвязанная кривая → `GetEndPoint(0)`.
- `TryGetCurveMidpoint` — `Evaluate(0.5, true)`; несвязанная — начало.
- `TryGetBoundingBoxCenter` — `(Min + Max) * 0.5` в глобальных координатах (`get_BoundingBox(null)`).
- `IntegerValueOrValueEquals` — сравнение `ElementId` с `BuiltInCategory` с учётом версии API.

**`TryGetVisualCenterMm(element, strategy, sortPosition)`** — возвращает середину кривой только
для `CurveTopLeft` (чтобы маркеры не сходились в общих углах), для остальных — `sortPosition`.

> Так как ни одна категория не использует `CurveTopLeft`, `VisualCenter` в проде всегда равен
> `Position`. Логика предпросмотра при этом полностью рабочая и покрыта тестом
> (`Build_WhenVisualCenterDiffersFromSortPosition_...`). Комментарий в коде при этом говорит
> «для стен (CurveTopLeft)», хотя стены — `CurveMidpoint`. См. findings.

### 5.4. `RevitDocumentWriter` (333 строки) — самый ответственный класс записи

**`Apply(UIApplication, NumberingApplyRequest)`**:

```text
1. TryValidateTargetDocument        → статус + совпадение ключа документа (иначе Abort)
2. PrepareWritableItems             → фильтрация + пакетный CheckoutElements
3. ExecuteWriteTransaction          → одна Transaction + IFailuresPreprocessor
4. _reader.ReadCategory              → свежие данные для UI
5. ApplyResult(Succeeded: true, Updated, Unchanged, Skipped, Warnings, ElapsedMs)
```

**Шаг 1 — `TryValidateTargetDocument`.** `GetDocumentStatus` + сравнение `status.Document.Key`
с `request.ExpectedDocument.Key` (`Ordinal`). Причины отказа: нет документа, не поддержан,
`null`-идентификация, либо «Активный документ сменился на «X». Запись отменена для защиты модели».
Возвращает `ApplyWithReloadResult` с `Succeeded: false`, `ReloadedCategory: null` —
через `CreateAbortedResult`.

**Шаг 2 — `PrepareWritableItems`** (до транзакции, чтобы не открывать её зря):

- элемент не найден → `SkippedElementInfo("Элемент удален из модели")`;
- `IsWorkshared`:
  - `WhereWorksharingPreWrite`:
    - `GetModelUpdatesStatus` = `UpdatedInCentral`/`DeletedInCentral` → «устарел или удален
      в центральной модели (требуется синхронизация)»;
    - `GetCheckoutStatus == OwnedByOtherUser` → «Занят другим пользователем: <owner>»
      (`GetWorksharingTooltipInfo`, при сбое — «другой пользователь»);
  - прошедшие попадают в `candidateCheckoutIds`;
- параметра нет → «Параметр 'X' не найден»;
- `param.IsReadOnly` → «…доступен только для чтения»;
- остальные → `WritableElement(item, elem, param)`;
- `TryBatchCheckout(doc, candidateCheckoutIds)` — один `WorksharingUtils.CheckoutElements`;
  исключение проглатывается (частичный захват отфильтруется повторной проверкой внутри транзакции).

**Шаг 3 — `ExecuteWriteTransaction`**:

```csharp
using (var tx = new Transaction(doc, "Нумерация элементов")) {
    var fho = tx.GetFailureHandlingOptions();
    fho.SetFailuresPreprocessor(preprocessor);   // RevitFailuresPreprocessor
    fho.SetClearAfterRollback(true);
    tx.SetFailureHandlingOptions(fho);
    tx.Start();
    foreach (WritableElement) TryWriteElementParameter(...);
    tx.Commit();
}
```

Одна транзакция = **ровно один шаг Undo**; предупреждения Revit (дубликаты Mark) не показываются
пользователю, а собираются препроцессором.

**`TryWriteElementParameter`** — повторные проверки непосредственно перед `Set`:

- снова `GetCheckoutStatus`: если элемент заняли, пока шла подготовка → «Не удалось занять элемент
  (владелец: X)»;
- `param.IsReadOnly` стал `true` → «стал недоступен для записи»;
- текущее значение уже равно целевому (`Ordinal`) → `unchangedCount++` (без `Set` — не «загрязняем»
  элемент);
- `param.Set(newValue)`:
  - `true` → `updatedCount++`;
  - `false` → «Revit отклонил запись значения параметра»;
  - исключение → «Ошибка записи (возможно, ограничение группы или блокировка): …»
    (типичный кейс — элемент в модельной группе).

**Шаг 4** — перечитывание категории тем же `_reader.ReadCategory` (новый `Stopwatch`, новый
`[PERF]` внутри `NumberingApplicationService.ApplyPlanAsync`).

**Что важно знать:**

- `tx.Commit()` не обёрнут в `try/catch`: исключение уйдёт в `ExternalEvent` → `Task` →
  `MainViewModel` покажет ошибку. Транзакция при этом откатится (`ClearAfterRollback`),
  но пользователь не получит частичный отчёт.
- `Skipped` собирается заранее и в процессе; `ApplyResult.Succeeded` всегда `true`, если не
  сработал шаг 1.

### 5.5. `RevitFailuresPreprocessor`

**Файл:** `Services/RevitFailuresPreprocessor.cs`. `IFailuresPreprocessor`.

`PreprocessFailures`: перебирает сообщения; `FailureSeverity.Warning` → `DeleteWarning(msg)`
и `_warningCounts[text]++` (по тексту, `Ordinal`). Ошибки (`Error`) **не** трогает —
`FailureProcessingResult.Continue`. `GetAggregatedWarnings()` отдаёт список вида
`"Дублирование значений Mark (×3)"`.

Экземпляр создаётся на одну транзакцию — счётчики не переносятся между записями.

### 5.6. `RevitDocumentEventsBridge` (142 строки)

`IDocumentEventsSource`. `Attach(UIControlledApplication)` / `Detach()`.

| Событие Revit | Обработчик | Что поднимает |
| :--- | :--- | :--- |
| `ViewActivated` | `OnViewActivated` | `ActiveDocumentChanged` со статусом документа текущего вида (в т.ч. переключение между документами) |
| `ControlledApplication.DocumentClosing` | `OnDocumentClosing` | `DocumentClosing` с `DocumentIdentity` (ключ/заголовок/путь) |
| `ControlledApplication.DocumentClosed` | `OnDocumentClosed` | если `Documents.Size == 0` → `ActiveDocumentChanged` со статусом «нет документа» |
| `SelectionChanged` (`#if REVIT2023_OR_GREATER`) | `OnSelectionChanged` | `SelectionChanged` со списком `long` |

Все обработчики в `try/catch` с логом: исключение в событии Revit не должно всплывать.
Для 2021–2022 событие `SelectionChanged` не подписано (в компиляции поле события остаётся,
`#pragma warning disable CS0067`) — это и есть причина ограничения «в 2021–2022 нужна кнопка
«Обновить»».

---

## 6. Предпросмотр во вьюпорте (`DirectContext3D`)

### 6.1. `RevitGridPreviewServer` (158 строк)

`IDirectContext3DServer, IDisposable`. Постоянный `ServerGuid = D7A9C3F1-…`.

- `GetServiceId()` → `ExternalServices.BuiltInExternalServices.DirectContext3DService`.
- `UseInTransparentPass` → `false` (всё непрозрачное, основной проход).
- `UsesHandles` → `false`.
- `Register()`/`Unregister()` → `DirectContext3DServerRegistrar`.
- `SetScene(documentKey, scene)` / `Clear()` → `PreviewSceneStore`.
- `CanExecute(view)` — быстрый фильтр: вид валиден, не шаблон, `TryResolveApplicableLayers` дал слой.
- `GetBoundingBox(view)` — `Outline` в футах по применимым слоям (отсечение Revit).
- `RenderScene(view, displayStyle)` — если не прервано (`DrawContext.IsInterrupted()`), получить
  снимок сцены, отфильтровать слои, посчитать `renderZ` (для плана — квантованный, чтобы кэш
  не инвалидировался на микроколебаниях), вызвать `PreviewBufferCache.RenderView`.
- `Dispose()` — `Clear` + `Dispose` кэша.

### 6.2. `RevitViewportPreviewService`

`IViewportPreviewService`. `UpdatePreviewAsync` → `_server.SetScene(document.Key, scene)` +
`RequestRedrawAsync`; `ClearPreviewAsync` → `_server.Clear()` + перерисовка.

`RequestRedrawAsync` — **коалесцирование**: `Interlocked.Exchange(ref _redrawScheduled, 1)`;
если уже 1 — выходим (следующий кадр всё равно возьмёт свежую сцену из store). Внутри
`ExternalEvent`: сброс флага, `uiApp.ActiveUIDocument?.UpdateAllOpenViews()`. Ошибки отмены/остановки
очереди обрабатываются отдельно, прочие — `Warning` в лог.

Почему так: перетаскивание ползунка настройки даёт десятки обновлений в секунду; без коалесцирования
очередь `ExternalEvent` забивалась бы запросами перерисовки.

### 6.3. `PreviewSceneStore` + `PreviewSceneSnapshot`

`PreviewSceneSnapshot(long Version, string? DocumentKey, ViewportPreviewScene Scene)` —
неизменяемый снимок. Store: `lock`, `SetScene` (Version+1), `Clear` (если уже пусто и ключ null —
no-op, версия не растёт), `GetSnapshot`.

Три потока встречаются здесь: UI/фон (пишет), ExternalEvent (читает при перерисовке),
графический поток DirectContext3D (читает при рендере). `lock` — самый простой корректный вариант.

### 6.4. `RevitPreviewViewResolver` (226 строк) — «на каком виде что рисовать»

`TryResolveApplicableLayers(view, snapshot, out layers, out planRenderZ)`:

1. сцена не пуста и `DocumentKey` задан;
2. тип вида поддержан: `FloorPlan`, `CeilingPlan`, `AreaPlan`, `EngineeringPlan`, `ThreeD`;
3. `view.Document.GetDocumentKey() == state.DocumentKey` (иначе чужая сцена);
4. `ViewPlan` → берётся **только** слой `viewPlan.GenLevel` (по `LevelId`), при отсутствии — `false`;
   `planRenderZ = ComputePlanRenderZFeet(...)`;
5. `View3D` → все непустые слои.

`ComputePlanRenderZFeet` — учёт `ViewRange`:

- обычные планы: `cutZ + min(0.5 ft, (topZ - cutZ) * 0.35)`, иначе `cutZ + 0.08`, иначе
  `topZ - 0.15`, иначе `GenLevel.Elevation + 1500 мм`. Смысл — рисовать **выше** `CutPlane`,
  чтобы линии не тонули в заливке рассечённых стен;
- `CeilingPlan`: наоборот, **ниже** `CutPlane` (`cutZ - min(0.5, (cutZ - bottomZ)*0.35)` и т.д.),
  потому что там смотрят снизу вверх.

`TryResolvePlaneZFeet` разворачивает `PlanViewRange.GetLevelId/GetOffset`, корректно обрабатывая
`Unlimited`, `LevelAbove`, `LevelBelow`, `Current`.

`ComputeBoundingBox` — min/max по X/Y слоёв и Z (`planRenderZ` для плана,
`ElevationMm * MmToFeet + ThreeDZOffsetFeet` для 3D), с запасом 0.5 ft.

### 6.5. `PreviewBufferCache` (302 строки) — GPU-буферы

- `MaxSegmentsPerBuffer = 25_000` (50 000 вершин — влезает в 16-битный индекс).
- `_viewBuffers : Dictionary<long /*View.Id*/, CachedViewBuffers>`, `lock (_renderLock)`.
- `RenderView(viewId, version, renderZQuantized, layers, isPlan, planRenderZ)`:
  1. `EvictStaleVersionBuffers(version)` — выбросить буферы видов, у которых версия сцены старая
     (включая уже закрытые виды — иначе утечка GPU-памяти);
  2. если для вида нет кэша / версия / квантованный Z изменились → пересобрать;
  3. `DrawContext.FlushBuffer(...)` по чанкам, прерываясь на `DrawContext.IsInterrupted()`.
- `BuildBuffersForView` — «расплющивает» сегменты слоёв в список `(Segment, ZFeet)`, режет на чанки
  по 25 000, палитра общая, `finally` диспозит `ColorWithTransparency`.
- `CreateChunk` — `VertexBuffer`/`IndexBuffer` размера по числу вершин/индексов
  (`VertexPositionColored.GetSizeInFloats()`, `IndexLine.GetSizeInShortInts()`),
  каждая линия = 2 вершины + `IndexLine(baseVertex, baseVertex+1)`, `PositionColored` + `EffectInstance`.
  При ошибке всё локально созданное диспозится и исключение пробрасывается.
- `Dispose` — диспозит все кэши.

Почему кэш по `(ViewId, Version, Z)`: Revit вызывает `RenderScene` на каждый кадр; пересборка
10 000 отрезков каждый кадр убила бы FPS. Версия сцены инкрементируется только при `SetScene/Clear`,
а Z — квантуется (`Round(z * 10_000)`), чтобы субмикронные колебания не сбрасывали кэш.

### 6.6. `PreviewColorPalette`

12 непрозрачных цветов, индекс = `(int)PreviewLineKind`: единый синий цвет для всех линий сетки
(границы ряда/стороны/столбцы — сплошные, без осевых линий), оранжевый маршрут
(в ряду/перенос/стрелка), зелёный/бирюзовый/красный/янтарный маркеры, почти чёрные цифры.

### 6.7. `DirectContext3DServerRegistrar`

Регистрация в `MultiServerService`:

- `Register`: если сервис недоступен → `Warning` и выход (предпросмотр просто не работает);
  `AddServer`, если ещё не зарегистрирован; **добавить** свой `Guid` к активным, не затирая
  чужие плагины (важно: `SetActiveServers` перезаписывает список целиком);
- `Unregister`: убрать свой `Guid` из активных, `RemoveServer`; всё в `try/catch`, `_isRegistered = false`
  в `finally`.

---

## 7. Полный список типов слоя Revit

| Файл | Тип | Роль | Кто использует |
| :--- | :--- | :--- | :--- |
| `App.cs` | `App` | `IExternalApplication`, лента, startup/shutdown | Revit |
| `DependencyInjection/PluginHost.cs` | `PluginHost` | DI, окно, жизненный цикл | `App`, `OpenNumberingCommand` |
| `Commands/OpenNumberingCommand.cs` | `OpenNumberingCommand` | кнопка ленты | Revit |
| `Categories/RevitCategoryDefinition.cs` | record | полное описание категории | Registry, Reader, Writer |
| `Categories/RevitCategoryRegistry.cs` | `RevitCategoryRegistry` | 4 категории + фильтр помещений | DI, Reader, Writer, SettingsService |
| `Categories/LocationExtractionStrategy.cs` | enum | стратегия точки | Registry, Extractor |
| `Compatibility/RevitApiExtensions.cs` | static | Id + ключ документа 2021↔2025 | Reader, Writer, Bridge, Resolver, Server |
| `Services/AssemblyResolver.cs` | static (`net48`) | подгрузка DLL | `App` |
| `Services/RevitExternalEventQueue.cs` | `RevitExternalEventQueue` | маршалинг в главный поток | Gateway, PreviewService, PluginHost |
| `Services/RevitDocumentGateway.cs` | `RevitDocumentGateway` | `IRevitDocumentGateway` | Application |
| `Services/RevitDocumentReader.cs` | `RevitDocumentReader` | чтение статуса/категории | Gateway, Writer, Bridge |
| `Services/RevitDocumentWriter.cs` | `RevitDocumentWriter` | запись одной транзакцией | Gateway |
| `Services/RevitFailuresPreprocessor.cs` | `RevitFailuresPreprocessor` | подавление предупреждений | Writer |
| `Services/RevitElementLocationExtractor.cs` | static | позиция в мм | Reader |
| `Services/RevitDocumentEventsBridge.cs` | `RevitDocumentEventsBridge` | `IDocumentEventsSource` | UI |
| `Services/RevitGridPreviewServer.cs` | `RevitGridPreviewServer` | `IDirectContext3DServer` | PluginHost, PreviewService |
| `Services/RevitViewportPreviewService.cs` | `RevitViewportPreviewService` | `IViewportPreviewService` | Application |
| `Services/Preview/PreviewSceneStore.cs` | store + snapshot | потокобезопасное состояние сцены | Server, Resolver, Cache |
| `Services/Preview/RevitPreviewViewResolver.cs` | static | вид → слои + Z + Outline | Server, Cache |
| `Services/Preview/PreviewBufferCache.cs` | cache | GPU-буферы по виду/версии | Server |
| `Services/Preview/PreviewColorPalette.cs` | static | палитра | Cache |
| `Services/Preview/DirectContext3DServerRegistrar.cs` | registrar | внешняя служба | Server |

---

## 8. Правила, которые нельзя нарушать в этом слое

1. **Любой доступ к `Document`/`Element` — только в главном потоке Revit** (через
   `RevitExternalEventQueue`). Фоновые `Task.Run` в Application/UI не должны получать `Element`.
2. **Одна транзакция на всю запись** — иначе несколько шагов Undo и риск частичной записи.
3. **Не бросать исключения в события Revit** — всё в `try/catch` + лог.
4. **Не затирать чужие DirectContext3D-серверы** — работать со списком активных аккуратно.
5. **Ключ документа сравнивать всегда** перед записью и перед отрисовкой сцены.
6. **`ExternalEvent.Create` — только в `OnStartup`**, иначе Revit бросит исключение.