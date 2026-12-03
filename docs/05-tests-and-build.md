# Тесты, сборка, установка

## 1. Тестовый проект

`tests/NumberingPlugin.Tests` — `net8.0-windows`, `UseWPF=true`, xUnit 2.5.3.
Ссылается на `Domain`, `Application`, `UI`; **на `Revit` не ссылается** — поэтому тесты идут
без Revit вообще (важное архитектурное свойство: всё, что нельзя протестировать без Revit,
изолировано в одном проекте).

Фактический прогон (актуально):

```text
dotnet test tests\NumberingPlugin.Tests\NumberingPlugin.Tests.csproj -c R2025
Пройдено: 63, не пройдено: 0, пропущено: 0
```

### 1.1. Состав по файлам

| Файл | Что проверяет |
| :--- | :--- |
| `Domain/NumberingTemplateParserTests.cs` | валидные шаблоны, регистронезависимые токены, `\{`/`\}`, пустой ввод, все виды ошибок |
| `Domain/SpatialPointSelectorTests.cs` | верхняя-левая точка для вертикальных/горизонтальных/кривых стен, устойчивость к субмиллиметровому шуму |
| `Domain/SpatialGridSorterTests.cs` | регулярная сетка `ColumnWidthMm × RowHeightMm`, порядок рядов/столбцов, неразмещённые в конце по Id, детерминизм |
| `Domain/NumberingPlannerTests.cs` | сброс счётчика и порядок уровней + «Без уровня», обе стратегии конфликтов, read-only сохраняет слот |
| `Domain/ViewportPreviewBuilderTests.cs` | пустой план, состав сегментов, 7 бюджетов (160/55/40/28/25/20/3) с проверкой «не превысили», 15 000 элементов, `VisualCenter` ≠ `Position` |
| `Domain/ElementSearchFilterTests.cs` | поиск по Id/имени/уровню/значению, регистр, «без уровня», пробельный запрос |
| `Domain/PerformanceBenchmarkTests.cs` | 15k: поиск < 250 мс, полный план < 1000 мс (с JIT-warmup) |
| `Application/JsonSettingsRepositoryTests.cs` | round-trip настроек + per-category шаблонов и `ColumnWidthMm`/`RowHeightMm`; повреждённый JSON → лог + `.bak` + дефолты |
| `Application/NumberingApplicationServiceTests.cs` | неявный охват по выделению + конфликт вне охвата; `ShowAllOverride` + поиск; настройки; предпросмотр (build/update/clear) |
| `UI/MainViewModelTests.cs` | инициализация, блокировка при ошибке шаблона, охват по выделению + «Показать все», закрытие документа, запись/сводка, переключатель сетки, скрытие окна |
| `UI/UiComponentsTests.cs` | `SelectionScopeTracker`, `ApplySummaryStateViewModel`, `DebouncedAsyncRunner` |
| `UI/WindowBindingsTests.cs` | реальный рендер `MainWindow` + `ApplySummaryWindow` в STA-потоке, поиск ошибок биндинга, все 5 UserControl в дереве |
| `UI/StaDispatcherThreadTests.cs` | `Invoke`/`Post` выполняются на выделенном STA-потоке, `Post` не блокирует вызывающий поток |

### 1.2. Фейки (`tests/.../Fakes`)

| Фейк | Роль | Особенности |
| :--- | :--- | :--- |
| `FakeRevitDocumentGateway` | `IRevitDocumentGateway` | `ElementsByCategory`, `SelectedIds`, `SimulatedApplySkips`, `SimulatedWarnings`; при записи реально мутирует `ElementSnapshot` через `with { CurrentValue = ... }` и «перечитывает» категорию — поэтому тест `ApplyCommand_CleanApply_...` может утверждать `NewValue == CurrentValue` |
| `FakeCategoryRegistry` | `ICategoryRegistry` | те же 4 категории, что в бою |
| `FakeDocumentEventsSource` | `IDocumentEventsSource` | `RaiseActiveDocumentChanged/DocumentClosing/SelectionChanged` |
| `FakeViewportPreviewService` | `IViewportPreviewService` | счётчики `UpdateCalls`/`ClearCalls`, `LastScene` |
| `FakeAppLogger` | `IAppLogger` | копит `Errors` и `PerfLogs`, `Info/Warning` — no-op |
| `InMemorySettingsRepository` | `ISettingsRepository` | хранит `Clone()`, считает `SaveCount` |

Замечание по достоверности: `FakeRevitDocumentGateway.LoadCategoryAsync` возвращает в качестве
выделения **только элементы текущей категории**, тогда как настоящий reader отдаёт **сырое**
выделение (включая чужие категории). Поведение «выбрано чужое → таблица не пустеет» тестами
не покрыто (проверяется только вручную). См. findings.

### 1.3. Что тестами не покрыто

- `Revit`-слой целиком: `RevitDocumentReader/Writer`, Worksharing-ветки, `IFailuresPreprocessor`,
  `RevitPreviewViewResolver` (расчёт `Z` по `ViewRange`), `PreviewBufferCache`, регистрация сервера.
  Это осознанно (без Revit не запустить), но означает, что регрессии в записи ловятся только вручную.
- `FileAppLogger` (нет теста на формат/потокобезопасность).
- `NumberingSettingsViewModel` (проверяется косвенно через `MainViewModel`).
- `AssemblyResolver`, `App`, `PluginHost`, `OpenNumberingCommand`.

---

## 2. Сборка

### 2.1. `Directory.Build.props`

Общие свойства: `Configurations = Debug;Release;R2021…R2025`, `PlatformTarget = x64`,
`LangVersion = latest`, `Nullable = enable`, `ImplicitUsings = enable`, `Deterministic = true`,
portable PDB. Для `net48` подключается `Microsoft.NETFramework.ReferenceAssemblies` —
это позволяет собирать `net48` на машине без установленного .NET Framework targeting pack.

Маппинг конфигураций:

| Configuration | RevitVersion | RevitTargetFramework |
| :--- | :--- | :--- |
| `Debug` / `Release` / пусто | 2024 | `net48` |
| `R2021` … `R2024` | 2021…2024 | `net48` |
| `R2025` | 2025 | `net8.0-windows` |

Символы компиляции: `REVIT_2021` … `REVIT_2025` + накопительные `REVIT2021_OR_GREATER` …
`REVIT2025_OR_GREATER`. Именно на них завязаны `#if` в `RevitApiExtensions`,
`RevitDocumentEventsBridge`, `RevitElementLocationExtractor`, `JsonSettingsRepository`
(`NET5_0_OR_GREATER`), `AssemblyResolver`/`App` (`NETFRAMEWORK`).

### 2.2. Проекты

| Проект | TFM | Особенности |
| :--- | :--- | :--- |
| `NumberingPlugin.Domain` | `net48;net8.0` | без пакетов вообще |
| `NumberingPlugin.Application` | `net48;net8.0` | `Newtonsoft.Json` 13.0.3 |
| `NumberingPlugin.UI` | `net48;net8.0-windows` | `UseWPF`, `CommunityToolkit.Mvvm` 8.4.0 |
| `NumberingPlugin.Revit` | `$(RevitTargetFramework)` | `UseWPF`, `CopyLocalLockFileAssemblies=true`, `OutputPath=bin\$(Configuration)\` (без TFM в пути), `Microsoft.Extensions.DependencyInjection` 8.0.0, `Newtonsoft.Json`, `Nice3point.Revit.Api.RevitAPI(+UI)` с `ExcludeAssets="runtime"` (RevitAPI.dll не копируется — она есть у Revit) |
| `NumberingPlugin.Tests` | `net8.0-windows` | xUnit, `IsTestProject` |

`Nice3point.Revit.Api.*` версия `$(RevitVersion).*` — пакеты предоставляют reference assemblies
конкретной версии Revit; поэтому один и тот же код собирается под 2021–2025.

`AppendTargetFrameworkToOutputPath=false` + `OutputPath=bin\$(Configuration)\` — чтобы
`scripts/install-addin.ps1` копировал ровно `src\NumberingPlugin.Revit\bin\R2024\*`.

### 2.3. Сборка и установка

Одним кликом: `install.cmd` (обёртка с `-ExecutionPolicy Bypass`, без прав администратора) —
**без аргументов ставит все версии 2021–2025**, `install.cmd 2021` — только одну. Или напрямую
`.\scripts\install-addin.ps1 [-RevitVersion <Version>]`. Флаги: `-SkipBuild` (без пересборки),
`-Uninstall` (удалить), `-Force` (игнорировать проверку «Revit запущен»).

Скрипт:

1. проверяет, что Revit не запущен (иначе DLL заблокированы) — просит закрыть (`-Force` отключает);
2. `dotnet build ... -c R<Version>` (если не `-SkipBuild`), проверка `$LASTEXITCODE`;
3. **очищает** каталог `%AppData%\Autodesk\Revit\Addins\<Version>\NumberingPlugin` (идемпотентность —
   старые DLL не накапливаются);
4. копирует содержимое `bin\R<Version>` туда и манифест `Manifests\NumberingPlugin.addin` в `...\Addins\<Version>\`.

Замечание: манифест использует относительный путь `NumberingPlugin\NumberingPlugin.Revit.dll`,
поэтому имя папки `NumberingPlugin` менять нельзя без правки манифеста.

### 2.4. Манифест

`Manifests/NumberingPlugin.addin`: `Type="Application"`, `FullClassName="NumberingPlugin.Revit.App"`,
фиксированный `ClientId` (`A4E7B6D1-…`). `ClientId` должен быть стабильным: Revit использует его
для сопоставления надстройки при обновлениях.

---

## 3. Ручной чек-лист проверки в Revit (рекомендуемый)

1. Открыть проект `.rvt` (не `.rfa`), нажать кнопку → окно открывается немодально.
2. Повторное нажатие кнопки → то же окно активируется, состояние сохраняется.
3. Выделить элементы категории → таблица переключается в «Выбрано в модели», бейдж охвата синий.
4. «Показать все» → охват «видимые в таблице», бейдж серый.
5. Ввести невалидный шаблон → поле краснеет, текст ошибки под полем, «Применить» недоступен.
6. «Сетка на виде» → на плане видны ровные ячейки сетки/маршрут/цифры; переключение вида на другой этаж
   показывает только соответствующий слой; 3D — все уровни.
7. «Применить» → один шаг Undo; таблица показывает значения из модели; при пропусках
   автоматически открывается сводка.
8. Worksharing: элемент, занятый другим пользователем → в сводке «Занят другим пользователем: …»,
   остальные записываются.
9. Сменить документ при открытом окне → данные перечитываются, предпросмотр не «переезжает».
10. Закрыть документ → таблица пуста, «Применить» недоступен, графика во вьюпорте очищена.