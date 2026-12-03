# План доработки v2 (ветка `rework/v2`)

Цель: перенести в текущий проект (`NumberingTest`) удачные решения из соседней версии
(`D:\RiderProjects\IND\NumberingPlugin`) с учётом решений владельца. Полный сравнительный
разбор — в [07-cross-version-analysis.md](07-cross-version-analysis.md).

Репозиторий: `Delures/NumberingTest` (приватный, отдельный от `Delures/NumberingPlugin`).

## Решения владельца (обязательны)

1. **Сеточная сортировка** вместо адаптивной кластеризации рядов.
2. **Прогресс-бар + кнопка отмены** (цель — не замерзающий UI на 100k).
3. **Синтаксис шаблона `{N:3}` + `\{`/`\}`** — без миграции, старую версию не поддерживаем.
4. **Предпросмотр DirectContext3D оставить** и адаптировать под сетку.

## Ключевое инженерное решение (расхождение с буквой просьбы)

Владелец связывает «STA-поток» с «прогресс-бар + отмена». Фактически эти вещи независимы:

- текущий UI уже не блокируется на Revit API (все обращения — через `ExternalEvent`, математика —
  в `Task.Run`), поэтому **прогресс-бар анимируется** во время сбора/сортировки/планирования;
- перенос окна на отдельный STA-поток даёт анимированный прогресс только во время `Transaction.Commit`,
  но саму транзакцию всё равно нельзя отменить из UI и нельзя «разбить» (требование «один Undo»);
- перенос тянет риски (см. README §3.2 текущей версии) и ломает связку «`RunContinuationsAsynchronously`
  ↔ UI на потоке Revit».

**Решение:** прогресс + отмена реализуются **без** переноса окна на отдельный STA-поток.
Если после ревью это всё ещё нужно — отдельная задача (оценка +4–6 ч). Обоснование фиксирую в PR.

## Фазы (в порядке реализации)

### Фаза 1 — Синтаксис шаблона `{N:3}` + `\{`
- `SequenceToken`: `PaddingWidth` → `int?` (null = без паддинга).
- `NumberingTemplateParser`: backslash-экранирование, `{N:3}` (число ≥ 1), bare `}` = литерал.
- Дефолтные шаблоны категорий → `{N:3}`/`{N:2}`; кнопка вставки в XAML → `{N:3}`; фейки в тестах.
- Тесты парсера переписать.

### Фаза 2 — Сеточная сортировка + настройки геометрии
- `SpatialGridSorter` (регулярная сетка `columnWidthMm × rowHeightMm`, ячейки, внутри ячейки —
  расстояние от левого верхнего угла) вместо `RowClusterSpatialSorter`.
- `INumberingPlanner.BuildPlan` / `ISpatialSorter` принимают `columnWidthMm, rowHeightMm` вместо
  `rowToleranceMm`.
- Настройки: `RowToleranceMm` → `ColumnWidthMm` (1000) + `RowHeightMm` (500), пер-категорийно (Фаза 5).
- UI: два поля вместо одного.

### Фаза 3 — Предпросмотр под сетку
- `PreviewLevelLayoutCalculator` + `PreviewLayerSegmentEmitter`: полосы рядов → ячейки сетки
  (регулярные ряды по `rowHeightMm`, столбцы по `columnWidthMm`); маршрут/стрелки/маркеры/цифры — без изменений.
- Бюджет сегментов и 6 ступеней упрощения сохранить.

### Фаза 4 — Планировщик: резервирование read-only
- Значения read-only-элементов в скоупе добавляются в индекс «занятых» номеров (фикс бага дубликатов),
  **слот счётчика** за read-only сохраняется (текущее поведение).

### Фаза 5 — Пер-категорийные настройки
- `CategorySettings` — полный набор (template, startNumber, resetCounterPerLevel, conflictResolution,
  columnWidthMm, rowHeightMm, scope) на строковых ключах категорий.
- `ISettingsRepository` асинхронный per-category; `SettingsViewModel` — единственный владелец состояния.
- Убирает запись файла на каждый keystroke.

### Фаза 6 — Состояние UI: `IsPlanCurrent` + единый вход пересчёта
- `MainViewModel`: `_isPlanCurrent`, `InvalidatePlan()`, счётчик версии пересчёта,
  `CanApply` = `!IsRunning && !IsRecomputing && _isPlanCurrent && …`.
- `DebouncedAsyncRunner`: не `Dispose` CTS сразу после `Cancel`.

### Фаза 7 — In-place обновление строк
- `ElementRowViewModel.Update` (мутабельный, `false` при отсутствии изменений);
  `ElementsViewModel.Apply` + `CanPatchInPlace` (Reset только при смене состава/порядка).

### Фаза 8 — Автообновление по `DocumentChanged`
- `IDocumentEventsSource.DocumentChanged`; `RevitDocumentEventsBridge` → `DocumentChanged`;
  `MainViewModel` — дебаунс 350 мс, игнор собственной записи.

### Фаза 9 — Прогресс + отмена записи
- `NumberingProgress`/`NumberingStage`, `IProgress<...>` в сервисах; команда `Cancel` (`_writeCts`).

### Фаза 10 — Прочее
- `UnitUtils.ConvertFromInternalUnits` вместо `304.8`.
- `EnumDisplay`/`EnumExtensions` для подписей enum (убирает `ConflictModeOption`-хардкод).

## Критерии готовности
- `dotnet test -c R2025` зелёный (все тесты, включая переписанные под сетку/синтаксис).
- `dotnet build -c R2021` / `R2024` / `R2025` без ошибок.
- Документация (`docs/`, `README.md`) приведена к новому поведению.
- Ветка `rework/v2` запушена в `Delures/NumberingTest`.

## Что сознательно НЕ делаю
- Перенос окна на отдельный STA-поток (см. решение выше).
- Порт-сплит `IElementCollector`/`IElementWriter` (косметика, низкая ценность; `IRevitDocumentGateway` остаётся).
- Сокращение статусов плана с 5 до 3 (5 статусов лучше — питают счётчики/сводку).
