# NumberingPlugin — карта репозитория и документация по слоям

> **Статус:** документы `01`–`05` описывают **текущее финальное состояние** кода:
> регулярная сетка `SpatialGridSorter` (`ColumnWidthMm` × `RowHeightMm`), синтаксис `{N:3}` с
> экранированием `\{`, предпросмотр ровными ячейками сетки, UI на отдельном STA-потоке с
> прогрессом/отменой и недетерминированным индикатором «Применение транзакции...».
> `06-review-findings.md` — исторический снимок ревью до реворка; `07-cross-version-analysis.md` —
> сравнительный разбор с соседней версией (там `{N:000}`/полосы упоминаются как «было»).
> Источник истины — код и [README.md](../README.md).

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
              → ISpatialSorter.SortWithinLevel (регулярная сетка: ряды по RowHeightMm сверху вниз, элементы слева направо)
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

1. **Единицы:** внутри приложения всё в миллиметрах (`Point3D`, `Position`, ширина столбца и высота ряда сетки).
   Перевод `feet ↔ mm` — только в адаптере Revit (`304.8`), в двух местах: `RevitDocumentReader`
   и `RevitElementLocationExtractor`, плюс `RevitPreviewViewResolver.MmToFeet` для DirectContext3D.
2. **Id:** везде `long` (числовое значение `ElementId`). Конвертация спрятана в
   `RevitApiExtensions.GetIdValue/ToElementId` и работает и на `int`-API (2021–2023), и на `long`-API (2024+).
3. **Детерминизм:** любой порядок, влияющий на номера, заканчивается tie-breaker по `Element.Id`.
4. **UI не блокируется:** всё, что читает/пишет модель, идёт через `ExternalEvent`
   (главный поток Revit); вся математика — в `Task.Run`. Само окно живёт на отдельном
   STA-потоке (`StaDispatcherThread`), поэтому остаётся отзывчивым во время длинной записи.
5. **Потоки:** события Revit приходят на главный поток Revit; `UiThreadDispatcher` маршалит
   их в UI-поток (захваченный `SynchronizationContext`).
6. **Ошибки не всплывают в Revit:** в адаптере Revit почти каждый обработчик/рендер обёрнут
   в `try/catch` с логом, чтобы не уронить процесс `Revit.exe`.

## Быстрый справочник «где что искать»

| Вопрос | Файл |
| :--- | :--- |
| Как формируется номер по шаблону | `src/NumberingPlugin.Domain/Services/NumberingTemplateParser.cs`, `Domain/Models/NumberingTemplate.cs` |
| Почему элемент встал в такую ячейку сетки | `Domain/Services/SpatialGridSorter.cs` |
| Почему конфликт/пропуск/«недоступен» | `Domain/Services/NumberingPlanner.cs`, `Domain/Models/PlannedElementStatus.cs` |
| Почему запись отменилась | `Revit/Services/RevitDocumentWriter.cs` (`TryValidateTargetDocument`) |
| Почему сетка упростилась | `Domain/Services/Preview/PreviewDetailLevelSelector.cs` |
| Почему сетка не видна на конкретном виде | `Revit/Services/Preview/RevitPreviewViewResolver.cs` |
| Где DI-регистрации | `Revit/DependencyInjection/PluginHost.cs` |
| Где настройки на диске | `Application/Infrastructure/JsonSettingsRepository.cs` |
| Где логи и `[PERF]` | `Application/Infrastructure/FileAppLogger.cs` |