# Тесты, сборка, установка

## 1. Тестовый проект

`tests/NumberingPlugin.Tests` — `net8.0-windows`, `UseWPF=true`, xUnit 2.5.3.
Ссылается на `Domain`, `Application`, `UI`; **на `Revit` не ссылается** — поэтому тесты идут
без Revit вообще (важное архитектурное свойство: всё, что нельзя протестировать без Revit,
изолировано в одном проекте).

Фактический прогон на момент ревью:

```text
dotnet test tests\NumberingPlugin.Tests\NumberingPlugin.Tests.csproj -c R2025
Пройдено: 64, не пройдено: 0, пропущено: 0 (716 ms)
```

> В README указано «53 теста» — цифра устарела. См. findings.

### 1.1. Состав по файлам

| Файл | Тестов | Что проверяет |
| :--- | :--- | :--- |
| `Domain/NumberingTemplateParserTests.cs` | 14 | валидные шаблоны, регистронезависимые токены, `{{}}`, пустой ввод, 8 видов ошибок |
| `Domain/SpatialPointSelectorTests.cs` | 5 | вертикальная стена, горизонтальная с шумом (`Y` отличается на 0.4 мм), диагональ/тесселяция, пустой список |
| `Domain/RowClusterSpatialSorterTests.cs` | 8 | порядок рядов/элементов, неразмещённые в конце по Id, детерминизм при равных координатах, `ClusterWithinLevel` с границами, «волна», «лесенка», разрыв > допуска, допуск 0 |
| `Domain/NumberingPlannerTests.cs` | 3 | сброс счётчика и порядок уровней + «Без уровня», обе стратегии конфликтов, read-only сохраняет слот |
| `Domain/ViewportPreviewBuilderTests.cs` | 13 | пустой план, полный набор сегментов, `tolerance=0`, 7 бюджетов (160/55/40/28/25/20/3) с проверкой «не превысили», 15 000 элементов, `VisualCenter` ≠ `Position`, растянутый ряд |
| `Domain/ElementSearchFilterTests.cs` | 1 | поиск по Id/имени/уровню/значению, регистр, `"без уровня"`, пробельный запрос |
| `Domain/PerformanceBenchmarkTests.cs` | 1 | 15k: поиск < 250 мс, полный план < 1000 мс (с JIT-warmup) |
| `Application/JsonSettingsRepositoryTests.cs` | 2 | round-trip всех настроек + per-category шаблонов с регистронезависимым ключом; повреждённый JSON → лог + `.bak` + дефолты |
| `Application/NumberingApplicationServiceTests.cs` | 4 | неявный охват по выделению + конфликт вне охвата; `ShowAllOverride` + поиск; `NumberingSettingsService` (категория по ключу, fallback, шаблоны, сохранение); `ViewportPreviewApplicationService` (build/update/clear) |
| `UI/MainViewModelTests.cs` | 9 | инициализация, мгновенная блокировка при ошибке шаблона, охват по выделению + «Показать все», закрытие документа, чистая запись без модалки, только предупреждения, пропуски → автооткрытие, переключатель сетки, скрытие окна/закрытие документа → очистка |
| `UI/UiComponentsTests.cs` | 3 | `SelectionScopeTracker` (пересечение, 3 варианта описания, `Clear`), `ApplySummaryStateViewModel` (флаги, `CanExecute`, `Reset`), `DebouncedAsyncRunner` (отмена предыдущего, `onFinishedIfLatest` один раз) |
| `UI/WindowBindingsTests.cs` | 1 | реальный рендер `MainWindow` + `ApplySummaryWindow` в STA-потоке, поиск ошибок биндинга через `PresentationTraceSources`, проверка, что все 5 UserControl присутствуют в дереве |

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

```powershell
dotnet build NumberingPlugin.sln -c R2024
.\scripts\install-addin.ps1 -RevitVersion 2024
```

Скрипт:

1. `dotnet build ... -c R<Version>`, проверка `$LASTEXITCODE`;
2. `New-Item -Force` каталога `%AppData%\Autodesk\Revit\Addins\<Version>\NumberingPlugin`;
3. `Copy-Item ... -Recurse -Force` содержимого `bin\R<Version>` туда;
4. копирование `Manifests\NumberingPlugin.addin` в `...\Addins\<Version>\`.

Замечания:

- каталог назначения **не очищается** — после переименования/удаления сборок в нём останутся
  старые DLL (обычно безвредно, но может путать при отладке);
- манифест использует относительный путь `NumberingPlugin\NumberingPlugin.Revit.dll`, поэтому
  имя папки `NumberingPlugin` менять нельзя без правки манифеста.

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
6. «Сетка на виде» → на плане видны полосы/маршрут/цифры; переключение вида на другой этаж
   показывает только соответствующий слой; 3D — все уровни.
7. «Применить» → один шаг Undo; таблица показывает значения из модели; при пропусках
   автоматически открывается сводка.
8. Worksharing: элемент, занятый другим пользователем → в сводке «Занят другим пользователем: …»,
   остальные записываются.
9. Сменить документ при открытом окне → данные перечитываются, предпросмотр не «переезжает».
10. Закрыть документ → таблица пуста, «Применить» недоступен, графика во вьюпорте очищена.