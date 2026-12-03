# Сравнение с соседней версией (NumberingPlugin)

> **Сравнительный разбор (исторический).** Документ описывает развилки между текущей версией и
> соседней `NumberingPlugin`; часть решений уже перенесена в v2 (регулярная сетка, `{N:3}`,
> STA-поток, прогресс/отмена). Упоминания `{N:000}`/полос/«поток Revit» здесь — про состояние «до».

Второй репозиторий: `D:\RiderProjects\IND\NumberingPlugin` (тот же продукт, другая ветвь/поколение).
Ниже — разбор решений, которые в нём удачнее, чем в текущем (`NumberingTest`), с указанием
конкретных файлов, почему это лучше, ценой портирования и что портировать **не** стоит.

Обе версии — гексагон с одинаковыми слоями (`Domain/Application/UI/Revit`), но внутри есть
реальные развилки: STA-поток vs поток Revit, сетка vs кластеризация, `{N:3}` vs `{N:000}`,
пер-категорийные настройки vs плоские, автопересчёт с `IsPlanCurrent` vs «Применить по ToWriteCount».

---

## 0. Сводная таблица

| # | Решение в другой версии | Файл(ы) | Взять? | Усилие | Риск |
| :--- | :--- | :--- | :--- | :--- | :--- |
| 1 | Флаг актуальности плана `IsPlanCurrent` + единый вход пересчёта с версией | `UI/ViewModels/NumberingViewModel.cs` | **да** | среднее | низкий |
| 2 | ReadOnly-элементы в скоупе = источник конфликта | `Domain/Services/NumberingPlanner.cs:36-41` | **да (баг у нас)** | малое | низкий |
| 3 | In-place обновление строк таблицы (`ElementRowViewModel.Update` + patch) | `UI/ViewModels/ElementRowViewModel.cs`, `ElementsViewModel.cs` | **да** | среднее | средний |
| 4 | Автообновление по `DocumentChanged` (debounce, игнор своей записи) | `IDocumentEventsSource.DocumentChanged`, `DocumentViewModel`, `NumberingViewModel.OnDocumentEdited` | да | среднее | средний |
| 5 | Прогресс + отмена записи (`IProgress<NumberingProgress>`, `Cancel`) | `NumberingProgress`, `NumberingStage`, `NumberingViewModel.ApplyAsync/Cancel` | да (для 100k) | среднее | низкий |
| 6 | Пер-категорийные настройки (категория = корень) | `Domain/Models/Settings/CategorySettings.cs`, `Revit/Adapters/SettingsRepository.cs` | частично | высокое | средний |
| 7 | Порт-сплит `IElementCollector` / `IElementWriter` | `Application/Ports/*` | частично | среднее | низкий |
| 8 | Синтаксис шаблона `{N:3}` + `\{` + чекбокс сброса | `Domain/Services/TemplateParser.cs`, `SettingsViewModel` | на выбор | малое | средний (миграция) |
| 9 | `UnitUtils.ConvertFromInternalUnits` вместо `304.8` | `Revit/Adapters/ElementCollector.cs:203-208` | **да** | малое | низкий |
| 10 | Регулярная сетка вместо кластеризации | `Domain/Services/SpatialGridSorter.cs` | спорно | высокое | высокий |
| 11 | Весь UI на отдельном STA-потоке | `Revit/Infrastructure/StaThreadHelper.cs` | спорно | высокое | высокий |
| 12 | `EnumDisplay`/`NullLogger`/`CaptureCurrent` — мелочи | `Domain/Attributes`, `Application/Diagnostics`, `UiThreadDispatcher` | опционально | малое | низкий |

---

## 1. Гарантия актуальности плана — `IsPlanCurrent` + единый вход пересчёта

**Где:** `NumberingViewModel` — поля `_plan`, `_isPlanCurrent`, `_recomputeVersion`, `_recomputeCts`;
методы `InvalidatePlan()`, `RecomputeAsync(immediate, delay?)`, `CanApply()`.

Суть трёх механизмов, которых нет в текущем репо:

1. **`IsPlanCurrent`.** Любое изменение настроек/охвата/документа немедленно зовёт
   `InvalidatePlan()` → `_isPlanCurrent = false` + `ApplyCommand.NotifyCanExecuteChanged()`.
   Кнопка «Применить» гаснет **ещё до** завершения пересчёта — нельзя записать план, который
   уже не соответствует настройкам (в текущем репо между нажатием на поле и окончанием debounce
   `_currentPlan` формально «актуален», а `Apply` смотрит только на `ToWriteCount > 0`).

2. **`_recomputeVersion`.** Перед расчётом инкрементируется версия; после `await` результат
   отбрасывается, если `version != Volatile.Read(_recomputeVersion)`. Это защита от «гонки
   последнего записавшего» — старый, но медленный расчёт не перезапишет таблицу поверх нового.

3. **Единый вход.** Все триггеры (настройки, документ, выделение, ручное «Обновить», старт)
   идут через один `RecomputeAsync`, который отменяет предыдущий `CancellationTokenSource`
   и принимает свой `delay` (150 мс — настройки, 350 мс — модель).

`CanApply` в другой версии:
```csharp
!IsRunning && !IsRecomputing && _isPlanCurrent && _plan is not null
  && _plan.Entries.Any(e => e.Status == Ok) && Document.IsUsable && Settings.IsValid
```

**Почему лучше:** закрывает ровно мой finding №3 из текущего ревью (пересчёт во время записи /
запись по устаревшему плану) и делает состояние UI непротиворечивым по построению.

**Что портировать:** в `MainViewModel` добавить `_isPlanCurrent` (или переименовать текущий
`_currentPlan` в пару `_plan + _isPlanCurrent`), `InvalidatePlan()` при каждом `ScheduleRecompute`,
проверку версии в `RecomputePlanNowAsync`, и расширить `CanApply` на `!IsRecomputing && _isPlanCurrent`.
`DebouncedAsyncRunner` можно оставить, но перенять его улучшение — не `Dispose` CTS сразу после
`Cancel` (см. `RecomputeAsync`: `previous?.Cancel(); // не Dispose`), это закрывает и finding №16.

---

## 2. ReadOnly-элементы в скоупе = источник конфликтов (у нас — пробел)

**Где:** `NumberingPlanner.cs:35-41`.

```csharp
var effectiveUnavailable = new HashSet<string>(unavailableValues);
foreach (var el in sortedElements)
    if (el.IsReadOnly && !string.IsNullOrEmpty(el.CurrentValue))
        effectiveUnavailable.Add(el.CurrentValue);
```

В текущем репо конфликтный индекс (`outsideOccupied`) строится **только** по элементам вне охвата.
ReadOnly-элемент **внутри** охвата в этот индекс не попадает, поэтому:

- у него есть значение `С-001` (нельзя перезаписать);
- соседнему writable-элементу планировщик может назначить тот же `С-001`;
- в модель уедет дубликат Mark, который никак не подсвечен.

Другая версия заранее резервирует все значения read-only-элементов в наборе «неприкосновенных».
Это чистая выгода и, по сути, **баг текущей версии** (я его в первом ревью не выделил — исправляюсь).

**Разница в семантике счётчика:** другая версия `continue` на read-only **до** `counter++`,
то есть read-only слот **не** расходует. Текущая расходует слот намеренно (README §4 п.4 — чтобы
номера соседей не «съехали»). Здесь прав текущий подход, его надо **сохранить**, а перенести только
резервирование значений:

```csharp
// до основного цикла
foreach (var el in scopedElements)
    if (el.IsParameterReadOnly && !string.IsNullOrWhiteSpace(el.CurrentValue))
        outsideOccupied.TryAdd(el.CurrentValue.Trim(), new List<long> { el.Id });
```

Итог: слот сохраняется (текущий подход) **и** значение read-only не назначается повторно (другой подход).

---

## 3. In-place обновление строк таблицы

**Где:** `ElementRowViewModel` (мутабельный `ObservableObject` с `Update(...)`), `ElementsViewModel.Apply`
(+ `CanPatchInPlace`).

Текущий репо пересоздаёт все `ElementRowViewModel` и делает `Rows.ReplaceAll` на **каждый**
пересчёт — теряется позиция прокрутки, полный ре-рендер даже если изменился один номер.
Другая версия:

- `CanPatchInPlace(plan)`: если число строк и последовательность `ElementId` не изменились —
  обновить строки на месте (`_rows[i].Update(newValue, status)`).
- `Update` возвращает `false`, если ничего не поменялось (`Ordinal` сравнение) — тогда ноль
  уведомлений. На 100k это разница между «тишиной» и штормом `PropertyChanged`.
- `ReplaceAll` (одно событие Reset) — только при реальной смене состава/порядка.

Плюс бонус из README: «пересчёт с тем же составом и порядком обновляет строки на месте — нет
Reset, нет потери прокрутки, нет PropertyChanged-шторма».

**Цена/риск:** строки становятся мутабельными; поиск переезжает из Application-слоя в
`ICollectionView.Filter` по строкам (см. п. 4а ниже — семантическое отличие, надо решить осознанно).
Портировать стоит, но аккуратно: `ElementRowViewModel` сейчас иммутабельный и это упрощает рассуждения.

---

## 4. Автообновление по `DocumentChanged`

**Где:** `IDocumentEventsSource.DocumentChanged` (4-е событие), `DocumentViewModel.OnModelChanged`
(дедуп по ключу до/после маршалинга + `IsStale`), `NumberingViewModel.OnDocumentEdited`
(игнор при `IsRunning`, иначе `InvalidatePlan` + `RecomputeAsync(delay: 350 мс)`).

Текущий репо **не подписан** на изменения модели: после внешней правки (кто-то переименовал
элемент в соседнем окне/синхронизация) таблица устаревает вплоть до ручного «Обновить» или
повторной активации окна. Другая версия пересчитывает сама с дебаунсом 350 мс и сознательно
игнорирует `DocumentChanged` от **собственной** транзакции записи (`if (IsRunning) return`),
после которой пересчёт идёт явно.

**Что портировать:** добавить `DocumentChanged` в `IDocumentEventsSource`, в
`RevitDocumentEventsBridge` подписать `ControlledApplication.DocumentChanged`, в `MainViewModel`
добавить обработчик с дебаунсом и флагом `IsRunning`. Двухэтапный дедуп по ключу (до и после
`_dispatcher.Post`) — готовый образец в `DocumentViewModel`.

---

## 5. Прогресс и отмена записи

**Где:** `NumberingProgress`/`NumberingStage` (+ `EnumDisplay`), `NumberingService` принимает
`IProgress<NumberingProgress>`, `NumberingViewModel` — `ProgressValue/ProgressMax/IsRunning/HasResult`
и команда `Cancel` (`_writeCts`).

Текущий репо: ни прогресса, ни отмены — на 100k запись может занимать секунды «молча».
Другая версия показывает стадии `Сбор → Сортировка → Планирование → Запись` и позволяет
прервать запись. Портирование оправдано, если целевая модель ≥ 10 000 элементов (в README
текущей версии прямо запланирован замер на 10 000+, но инфраструктуры прогресса нет).

---

## 6. Пер-категорийные настройки (категория = корень)

**Где:** `Domain/Models/Settings/CategorySettings.cs`, `Revit/Adapters/SettingsRepository.cs`.

```json
{ "-2000011": { "template": "С-{Уровень}-{N:3}", "startNumber": 1, "resetCounterPerLevel": true,
  "conflictResolution": "Skip", "columnWidthMm": 1000.0, "rowHeightMm": 500.0, "scope": "AllInCategory" } }
```

Для каждой категории хранится **полный** набор: шаблон, стартовый номер, сброс счётчика,
режим конфликтов, геометрия сетки, охват. В текущем репо пер-категорийно хранится только
`Template`, а допуск/старт/режим — глобальные. Для инструмента нумерации, где у каждой категории
свой шаг сетки и свой охват, «категория — корень» гибче.

**Минус другой версии:** ключ — числовое значение `BuiltInCategory` (`-2000011`). Текущий репо
использует читаемые строковые ключи (`"Walls"`), устойчивые к переименованию категории. Рекомендация:
портировать **структуру** (полный `CategorySettings` на категорию), но сохранить **строковые ключи**.

**Дополнительно:** асинхронный `ISettingsRepository` (`LoadAsync/SaveAsync` per-category) и
`SettingsViewModel` как единственный владелец состояния — «сервис настроек не читает и не сохраняет».
Это тоже чище, чем текущий `NumberingSettingsService` (который держит `PluginSettings` и лезет в файл
на каждый keystroke — мой finding №4). Портирование пер-категорийности автоматически убирает этот
finding, если сохранение перенести в `SaveAsync()` при смене категории/закрытии окна.

---

## 7. Порт-сплит `IElementCollector` / `IElementWriter`

**Где:** `Application/Ports/IElementCollector.cs`, `IElementWriter.cs`.

Вместо одного `IRevitDocumentGateway` (статус + чтение + запись) — два узких порта:
сбор снимков (`CollectAsync(category, scope, ct)`) и запись (`WriteAsync(entries, expectedDocument, ct)`).
Гранулярнее, проще фейковать (в тестах `FakeElementCollector`/`FakeElementWriter`), и контракт
явно фиксирует: «фильтрация категории — зона ответственности реализации, не контракта».

`WriteResult` в другой версии несёт `WrittenCount/Skipped/IsCancelled/CancelReason` — «отмена — это
состояние, а не исключение», что согласуется с принципом «не бросать в UI». Текущий `ApplyResult`
эквивалентен по смыслу (есть `Succeeded`/`AbortReason`), так что это косметическое улучшение,
а не необходимость.

---

## 8. Синтаксис шаблона: `{N:3}` + `\{` + чекбокс сброса

**Где:** `TemplateParser.cs`, `SettingsViewModel.ResetCounterPerLevel`.

| Аспект | Другая версия | Текущая |
| :--- | :--- | :--- |
| Разрядность | `{N:3}` → `001` (число = мин. ширина) | `{N:000}` (нули) |
| Экранирование | `\{` `\}` `\\` | `{{` `}}` |
| Сброс счётчика | чекбокс «Сбрасывать на каждом уровне» (если нет `{Уровень}`) | всегда сбрасывается |

`{N:3}` читается проще и не заставляет считать нули; `\{` — более привычный escape; чекбокс даёт
пользователю выбор, которого сейчас нет (сейчас при отсутствии `{Уровень}` сброс всегда есть —
README §4 п.7 фиксирует это как осознанное требование ТЗ).

**Цена:** смена синтаксиса ломает сохранённые шаблоны — нужна миграция `settings.json`
(конвертировать `{N:000}` → `{N:3}`) или поддержка обоих форматов на чтение. Решение — за Владом:
это UX-соглашение, а не технический долг.

---

## 9. `UnitUtils.ConvertFromInternalUnits` вместо `304.8`

**Где:** `ElementCollector.cs:203-208` vs текущий `RevitDocumentReader.FeetToMillimeters = 304.8`.

Конвертация через Revit API вместо жёсткой константы корректна при любых внутренних единицах
и не зависит от магического числа. Текущий код использует `304.8` в двух местах
(`RevitDocumentReader`, `RevitElementLocationExtractor`). Замена на `UnitUtils.ConvertFromInternalUnits(…, UnitTypeId.Millimeters)`
— маленькая правка без риска.

---

## 10. Регулярная сетка vs кластеризация (развилка, не очевидное улучшение)

**Где:** `SpatialGridSorter.Sort` — сетка `columnWidthMm × rowHeightMm`, ячейки `(row,col)`,
внутри ячейки — по расстоянию от левого верхнего угла.

Другая версия **осознанно отбросила** кластеризацию с адаптивным допуском и выбрала сетку
(аргумент: «детерминирована, один и тот же набор всегда даёт один порядок»). Текущая — наоборот,
отбросила сетку и выбрала гибридную кластеризацию рядов (аргументы в README §3.5: 499/501 мм у границы
ячейки разрываются в разные ряды, цепочка ближайшего соседа «уплывает» по диагонали).

Честная оценка:

- **Сетка** даёт два явных, понятных пользователю параметра («ширина столбца» + «высота ряда») —
  это реально лучше для UX: сейчас у текущей версии один параметр «полоса ряда», а столбцы существуют
  только как визуальная сетка в предпросмотре.
- **Сетка** привязывает начало координат к bounding box (см. `minX/minY/maxY`), то есть добавление
  одного крайнего элемента сдвигает **все** ячейки и может перевернуть порядок — это скрытый минус,
  которого нет в текущей кластеризации.
- **Кластеризация** устойчива к неравномерной расстановке (не требует подбора шага сетки).

Вывод: у другой версии лучше **набор параметров** (столбец + ряд), у текущей — **устойчивость
алгоритма**. Переносить сетку целиком не рекомендую; можно перенять идею «ширина столбца» как
дополнительный, уже существующий визуально, параметр — но это отдельная проработка.

---

## 11. UI на отдельном STA-потоке (развилка)

**Где:** `StaThreadHelper`, `NumberingWindow` живёт на своём потоке, `RevitTask` — единственный
канал в Revit.

Другая версия держит **весь** UI на отдельном STA-потоке (аргумент: «главное окно на Revit-потоке
замерзает при любом обращении к Revit API»). Текущая — наоборот, окно на Revit UI-потоке +
`Task.Run` для математики (README §3.2 перечисляет риски отдельного STA-потока: `Owner`, фокус,
зависание `Revit.exe` при выходе).

Оба варианта валидны, но есть **связка**, которую стоит зафиксировать: безопасность «простого» TCS
в `RevitTask` (без `RunContinuationsAsynchronously`) держится именно на том, что UI — на отдельном
потоке со своим `DispatcherSynchronizationContext`, куда `await` и возвращает управление. В текущей
версии, где окно на Revit-потоке, `RunContinuationsAsynchronously` в `RevitExternalEventQueue` —
правильная и необходимая защита. То есть это не «чужой код лучше», а две согласованные пары
«архитектура UI ↔ режим продолжений». Менять одно без другого нельзя.

Переносить STA-поток не рекомендую: текущий выбор задокументирован и рабочий, а миграция тянет
за собой `WindowInteropHelper.Owner`, жизненный цикл окна и обработку исключений потока.

---

## 12. Мелочи

| Решение | Где | Стоит ли |
| :--- | :--- | :--- |
| `EnumDisplayAttribute` + `EnumExtensions` (декларативные подписи enum, `EnumDisplayItem` для ComboBox) | `Domain/Attributes`, `Domain/Extensions`, `Domain/Models/Common` | да, убирает хардкод `ConflictModeOption` |
| `NullLogger` (no-op логгер по умолчанию) | `Application/Diagnostics/NullLogger.cs` | да, удобно для тестов/fallback |
| `UiThreadDispatcher.CaptureCurrent()` статик-фабрика | `UI/Infrastructure/UiThreadDispatcher.cs` | косметика |
| Прокси культуры на STA-потоке | `StaThreadHelper:48-49` | только если будет STA-поток |
| `LevelIndex` (кэш уровней отдельным типом) | `Revit/Adapters/LevelIndex.cs` | эквивалент текущего `BuildLevelCache`, тип чище |

---

## 13. Что в текущей версии уже лучше (не регрессировать при портировании)

1. **Предпросмотр во вьюпорте** (`DirectContext3D`): другая версия не имеет аналога вообще —
   ни `IViewportPreviewService`, ни сервера, ни «Сетки на виде». Это крупное преимущество текущей.
2. **`RevitExternalEventQueue` с `RunContinuationsAsynchronously`** и обработкой
   `ExternalEventRequest.Denied` — в чужой `RevitTask` этого нет (TCS по умолчанию, `Raise()` без
   проверки результата). При переходе на их код эти детали надо вернуть.
3. **Worksharing-проверки при записи** (checkout, `GetModelUpdatesStatus`, владелец через
   `GetWorksharingTooltipInfo`) — в другой версии не видны.
4. **5 статусов плана** (`Unchanged/WillUpdate/ConflictSkipped/ConflictAllowed/ReadOnlySkipped`)
   против 3 (`Ok/Conflict/ReadOnly`) — текущая модель точнее для сводки и отличия «дубликат
   разрешён» от «пропущен».
5. **Строковые ключи категорий** (`"Walls"`) против числовых `BuiltInCategory` в JSON — читаемее
   и устойчивее.
6. **`RangeObservableCollection` с suppression-флагом** — чуть безопаснее, чем прямой `Items.Clear/Add`
   в чужом `BulkObservableCollection` (по факту эквивалентны).

---

## 14. Приоритетный план портирования

| Приоритет | Что взять | Оценка | Риск |
| :--- | :--- | :--- | :--- |
| **Сразу** | Резервирование read-only значений в индексе конфликтов (п. 2) | 20 мин | низкий — это фикс бага |
| **Сразу** | `UnitUtils.ConvertFromInternalUnits` вместо `304.8` (п. 9) | 20 мин | низкий |
| **Высокий** | `IsPlanCurrent` + версия пересчёта + `CanApply` с `!IsRecomputing` (п. 1) | 2–3 ч | низкий |
| **Высокий** | In-place обновление строк (п. 3) | 4–6 ч | средний (смена модели строки) |
| **Средний** | `DocumentChanged` + автообновление с дебаунсом (п. 4) | 3–4 ч | средний |
| **Средний** | Прогресс + отмена записи (п. 5) | 3–4 ч | низкий |
| **Средний** | Пер-категорийные настройки на строковых ключах (п. 6) | 1–2 дня | средний (миграция JSON) |
| **На решение** | `{N:3}`/`\{`/чекбокс сброса (п. 8) — согласование UX | 2–3 ч | миграция шаблонов |
| **Не брать** | STA-поток (п. 11), сетка вместо кластеризации (п. 10) | — | высокий |

Ключевая мысль: сильнее всего у чужой версии **не алгоритм**, а **дисциплина состояния UI**
(`IsPlanCurrent`, единый вход, версия) и **уважение к read-only** (резервирование значений).
Их стоит перенести почти без оговорок. Остальное — развилки, где решение за человеком.