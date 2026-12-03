# NumberingPlugin — карта репозитория и документация по слоям

> ⚠️ **Важно:** документы `01`–`06` описывают состояние **до** реворка v2 (ветка `rework/v2`).
> В v2 изменились: синтаксис шаблона (`{N:3}` вместо `{N:000}`, экранирование `\{`), сортировка
> (регулярная сетка `SpatialGridSorter` вместо `RowClusterSpatialSorter`), настройки
> (`ColumnWidthMm`/`RowHeightMm` вместо `RowToleranceMm`), предпросмотр (ячейки сетки вместо полос),
> UI (`IsPlanCurrent`, in-place строки, прогресс/отмена, автообновление по `DocumentChanged`).
> Актуальное описание изменений — в [PLAN.md](PLAN.md) и [07-cross-version-analysis.md](07-cross-version-analysis.md);
> сам код — источник истины. Разделы, не затронутые реворком (Revit-адаптер, Worksharing,
> DirectContext3D-подсистема, тесты, сборка), по-прежнему актуальны.

Документ описывает проект «как он есть в коде», а не как он задумывался: каждый тип, его роль,
кто его создаёт, кто вызывает и на какие места стоит смотреть при доработке.

## Состав документации

| Файл | Что внутри |
| :--- | :--- |
| [01-domain.md](01-domain.md) | Чистая доменная модель и алгоритмы: шаблоны, сортировка, планирование, построение 2D-сцены предпросмотра |
| [02-application.md](02-application.md) | Порты (интерфейсы), сценарии приложения, DTO, JSON-настройки, файловый логгер |
| [03-ui.md](03-ui.md) | WPF/MVVM: ViewModel-и, инфраструктура (debounce, dispatcher, batch-коллекция), View и тема |
| [04-revit.md](04-revit.md) | Адаптер Revit API: composition root, ExternalEvent, чтение/запись, Worksharing, DirectContext3D |
| [05-tests-and-build.md](05-tests-and-build.md) | Тестовый проект, фейки, конфигурации сборки, манифест, установка |
| [06-review-findings.md](06-review-findings.md) | Результаты ревью: дефекты, риски, расхождения кода и документации, рекомендации |
| [07-cross-version-analysis.md](07-cross-version-analysis.md) | Сравнение с соседней версией (`NumberingPlugin`): что у неё лучше, что портировать, что не брать |

## Архитектура в одном экране

```text
                 ┌──────────────────────────────────────────────┐
                 │ NumberingPlugin.Revit (адаптер + composition) │
                 │ App, PluginHost, Commands, Revit Services     │
                 └───────────────┬──────────────────────────────┘
                                 │ зависит от
        ┌────────────────────────┼─────────────────────────┐
        ▼                        ▼                         ▼
 NumberingPlugin.UI      NumberingPlugin.Application  NumberingPlugin.Domain
 (WPF, MVVM)             (порты + сценарии + infra)   (модель + алгоритмы)
        │                        │                         ▲
        └────────────────────────┴─────────────────────────┘
                       зависит только «вниз»
```

Правило зависимостей соблюдается строго:

- `Domain` не ссылается вообще ни на что (кроме BCL), не знает про Revit, WPF и JSON;
- `Application` ссылается только на `Domain` + `Newtonsoft.Json`;
- `UI` ссылается на `Application` + `Domain`, про Revit API не знает;
- `Revit` — единственный проект, который знает и Revit API, и WPF, и DI, и все остальные слои.

Поэтому Revit можно заменить на другой CAD, реализовав пять портов
(`ICategoryRegistry`, `IRevitDocumentGateway`, `IDocumentEventsSource`,
`IViewportPreviewService`, `ISettingsRepository`) — остальной код менять не придётся.

## Поток данных (главный сценарий)

```text
Кнопка ленты
  → OpenNumberingCommand.Execute
    → PluginHost.ShowOrActivateWindow → MainWindow (DataContext = MainViewModel)
      → MainViewModel.InitializeAsync
        → NumberingApplicationService.LoadCategoryAsync
          → IRevitDocumentGateway.LoadCategoryAsync            (порт)
            → RevitDocumentGateway → RevitExternalEventQueue.RunAsync   (главный поток Revit)
              → RevitDocumentReader.ReadCategory
                → List<ElementSnapshot> + сырое выделение
        → MainViewModel.RecomputePlanNowAsync (Task.Run + debounce)
          → NumberingApplicationService.ComputePlan
            → ElementSearchFilter.Filter → (охват: выделение или вся категория)
            → ITemplateParser.Parse
            → INumberingPlanner.BuildPlan
              → ISpatialSorter.SortWithinLevel (ряды сверху вниз, элементы слева направо)
              → конфликты с номерами вне охвата
          → маппинг в ElementRowViewModel → RangeObservableCollection.ReplaceAll (один Reset)
          → ViewportPreviewApplicationService.BuildPreview (если включена «Сетка на виде»)
            → IViewportPreviewBuilder.Build (Domain, прогрессивное упрощение)
            → IViewportPreviewService.UpdatePreviewAsync
              → RevitGridPreviewServer.SetScene + UpdateAllOpenViews
      → Применить
        → NumberingApplicationService.ApplyPlanAsync
          → IRevitDocumentGateway.ApplyNumberingAsync
            → RevitDocumentWriter.Apply (одна Transaction, Worksharing, IFailuresPreprocessor)
              → перечитывание категории (ReloadedCategory)
        → ApplySummaryStateViewModel.RecordResult
          → строка статуса / автопоказ ApplySummaryWindow при пропусках
```

## Ключевые сквозные договорённости

1. **Единицы:** внутри приложения всё в миллиметрах (`Point3D`, `Position`, допуск ряда).
   Перевод `feet ↔ mm` — только в адаптере Revit (`304.8`), в двух местах: `RevitDocumentReader`
   и `RevitElementLocationExtractor`, плюс `RevitPreviewViewResolver.MmToFeet` для DirectContext3D.
2. **Id:** везде `long` (числовое значение `ElementId`). Конвертация спрятана в
   `RevitApiExtensions.GetIdValue/ToElementId` и работает и на `int`-API (2021–2023), и на `long`-API (2024+).
3. **Детерминизм:** любой порядок, влияющий на номера, заканчивается tie-breaker по `Element.Id`.
4. **UI не блокируется:** всё, что читает/пишет модель, идёт через `ExternalEvent`
   (главный поток Revit); вся математика — в `Task.Run`.
5. **Потоки:** события Revit приходят на главный поток Revit; `UiThreadDispatcher` страхует,
   если реализация порта поднимет событие из другого потока.
6. **Ошибки не всплывают в Revit:** в адаптере Revit почти каждый обработчик/рендер обёрнут
   в `try/catch` с логом, чтобы не уронить процесс `Revit.exe`.

## Быстрый справочник «где что искать»

| Вопрос | Файл |
| :--- | :--- |
| Как формируется номер по шаблону | `src/NumberingPlugin.Domain/Services/NumberingTemplateParser.cs`, `Domain/Models/NumberingTemplate.cs` |
| Почему элемент встал в такой ряд | `Domain/Services/RowClusterSpatialSorter.cs` |
| Почему конфликт/пропуск/«недоступен» | `Domain/Services/NumberingPlanner.cs`, `Domain/Models/PlannedElementStatus.cs` |
| Почему запись отменилась | `Revit/Services/RevitDocumentWriter.cs` (`TryValidateTargetDocument`) |
| Почему сетка упростилась | `Domain/Services/Preview/PreviewDetailLevelSelector.cs` |
| Почему сетка не видна на конкретном виде | `Revit/Services/Preview/RevitPreviewViewResolver.cs` |
| Где DI-регистрации | `Revit/DependencyInjection/PluginHost.cs` |
| Где настройки на диске | `Application/Infrastructure/JsonSettingsRepository.cs` |
| Где логи и `[PERF]` | `Application/Infrastructure/FileAppLogger.cs` |