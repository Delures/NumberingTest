# Слой Domain — модель и алгоритмы нумерации

`NumberingPlugin.Domain` (`net48;net8.0`) — «сердце» плагина, ноль внешних зависимостей.
Здесь нет ни Revit API, ни WPF, ни JSON: только `record`-модели и чистые функции/классы,
которые можно прогонять в юнит-тестах и в `Task.Run` без риска нарушить правила Revit API.

Всё в этом слое работает в **миллиметрах** и с `long`-идентификаторами.

---

## 1. Модели (`Domain/Models`)

### 1.1. `ElementSnapshot` — снимок элемента модели

**Файл:** `Models/ElementSnapshot.cs`
**Тип:** `sealed record`, 10 параметров + 4 вычисляемых свойства.

Зачем нужен: отвязать алгоритмы от `Autodesk.Revit.DB.Element`. `Element` живёт только в главном
потоке Revit, его нельзя тащить в `Task.Run`, он становится невалидным при закрытии документа.
`ElementSnapshot` — плоский неизменяемый DTO, который можно спокойно передавать между потоками,
кэшировать и сравнивать.

Поля:

| Поле | Смысл |
| :--- | :--- |
| `Id` | числовое `ElementId` (`long`) |
| `Name` | отображаемое имя: у помещений `ROOM_NAME`, иначе `Element.Name`, при пустом — `Элемент #{Id}` |
| `LevelId` / `LevelName` / `LevelElevationMm` | уровень размещения; `null`, если не определён |
| `CurrentValue` | текущее значение целевого параметра (`Mark` / `ROOM_NUMBER`), `""` — пусто |
| `Position` | опорная точка для сортировки, мм; `null` — координат нет |
| `IsParameterReadOnly` + `ReadOnlyReason` | параметр нельзя записать и почему |
| `VisualCenter` | визуальный центр для отрисовки маркеров/маршрута; `null` — равен `Position` |

Вычисляемые:

- `HasPosition` → `Position.HasValue`; используется сортировщиком и превью.
- `EffectiveVisualCenter` → `VisualCenter ?? Position`; используется только в предпросмотре.
- `HasLevel` → есть `LevelId` **или** непустой `LevelName`; используется группировкой уровней.
- `DisplayLevelName` → `"(Без уровня)"` при отсутствии уровня (для таблицы).
- `TemplateLevelName` → `"БезУровня"` при отсутствии уровня (для подстановки `{Уровень}`).

Почему две разные строки для «нет уровня»: в UI хочется читаемое `(Без уровня)` в скобках,
а в номер это попало бы с пробелами и скобками — поэтому для шаблона отдельное «слитное» значение.

**Кто создаёт:** `RevitDocumentReader.ReadCategory` (в тестах — руками).
**Кто читает:** `RowClusterSpatialSorter`, `NumberingPlanner`, `ElementSearchFilter`,
`PreviewLevelLayoutCalculator`, `ElementRowViewModel`, `SelectionScopeTracker`.

> ⚠️ XML-док параметра `Position` утверждает «для стен — левый верхний угол». Фактически стены
> настроены на `CurveMidpoint`, то есть там лежит середина кривой. Расхождение зафиксировано
> в [06-review-findings.md](06-review-findings.md).

---

### 1.2. `Point3D`

**Файл:** `Models/Point3D.cs`
**Тип:** `readonly record struct Point3D(double X, double Y, double Z)`.

Точка в мм. `struct`, чтобы не аллоцировать в цикле на 10 000+ элементов; `record struct` даёт
структурное сравнение «бесплатно». Используется абсолютно везде: `ElementSnapshot.Position`,
`PreviewSegment2D`, `SpatialPointSelector`.

---

### 1.3. `CategoryDescriptor`

**Файл:** `Models/CategoryDescriptor.cs`
**Тип:** `sealed record(Key, DisplayName, TargetParameterName, DefaultTemplate)`.

Доменное (не Revit-специфичное) описание категории: то, что нужно UI и настройкам.

- `Key` — стабильный ключ (`"Walls"`), живёт в `settings.json`; менять нельзя без миграции настроек.
- `TargetParameterName` — только для отображения («Параметр: Mark»).
- `DefaultTemplate` — шаблон, пока пользователь не сохранил свой.

**Кто создаёт:** `RevitCategoryRegistry` (преобразование из `RevitCategoryDefinition`), `FakeCategoryRegistry`.
**Кто читает:** `NumberingSettingsService`, `NumberingSettingsViewModel` (список категорий, подпись параметра).

---

### 1.4. Токены шаблона и `NumberingTemplate`

| Тип | Файл | Роль |
| :--- | :--- | :--- |
| `TemplateToken` (abstract record) | `Models/TemplateToken.cs` | базовый тип токена |
| `LiteralToken(string Text)` | `Models/LiteralToken.cs` | литеральный текст, `{{`/`}}` уже раскрыты |
| `LevelToken` | `Models/LevelToken.cs` | `{Уровень}` / `{Level}` |
| `SequenceToken(int PaddingWidth)` | `Models/SequenceToken.cs` | `{N}` → 1, `{N:000}` → 3 (1…9) |

`NumberingTemplate` (`Models/NumberingTemplate.cs`) — результат разбора: `RawPattern` + `Tokens`.
Единственный содержательный метод — `Format(string levelName, int sequenceNumber)`:
последовательно склеивает литералы, подставляет имя уровня и форматирует счётчик
(`"D{padding}"` в `InvariantCulture`, при `PaddingWidth == 1` — просто число).

Почему `StringBuilder(32)`: строка номера короткая, но метод вызывается N раз на каждый пересчёт
(и на каждый keystroke в поле шаблона), аллокации имеют значение.

---

### 1.5. Результаты планирования

**`NumberingPlan`** (`Models/NumberingPlan.cs`) — то, что видит UI и что уходит в запись:

| Поле | Смысл |
| :--- | :--- |
| `Items` | `PlannedElementNumber` **в порядке нумерации** (уровни снизу вверх, внутри — ряды/слева направо) |
| `ToWriteCount` | `WillUpdate + ConflictAllowed` |
| `UnchangedCount` | уже совпадает |
| `ConflictCount` | `ConflictAllowed + ConflictSkipped` |
| `SkippedCount` | `ConflictSkipped + ReadOnlySkipped` |

**`PlannedElementNumber`** (`Models/PlannedElementNumber.cs`) — один элемент плана:
`Element`, `PlannedValue`, `Status`, `HasConflict`, `ConflictingOutsideElementIds`, `Note`.
Свойство `ShouldWrite` → `WillUpdate | ConflictAllowed`; именно по нему `ApplyPlanAsync` набирает
`ElementWriteItem`.

**`PlannedElementStatus`** (`Models/PlannedElementStatus.cs`) — 5 состояний, каждое важно:

| Значение | Что значит | Попадает в запись |
| :--- | :--- | :--- |
| `Unchanged` | текущее == целевое | нет |
| `WillUpdate` | отличается, конфликтов нет | да |
| `ConflictSkipped` | номер занят вне охвата, режим «пропускать» | нет (но слот счётчика израсходован) |
| `ConflictAllowed` | номер занят, режим «разрешить дубликаты» | да |
| `ReadOnlySkipped` | параметр недоступен; слот счётчика израсходован | нет |

**`ConflictResolutionMode`** (`Models/ConflictResolutionMode.cs`) — `SkipConflictingElements` (0)
и `AllowDuplicates` (1). Значение по умолчанию — безопасное «пропускать».

**`ApplyResult`** (`Models/ApplyResult.cs`) — итог транзакции: `Succeeded`, `AbortReason`,
`UpdatedCount`, `UnchangedCount`, `Skipped`, `SuppressedWarnings`, `ElapsedMs`.
Создаётся в `RevitDocumentWriter`, читается `MainViewModel` и `ApplySummaryViewModel`.

**`SkippedElementInfo(long ElementId, string ElementName, string Reason)`** — строка для окна сводки.

---

### 1.6. Пространственные структуры

**`SpatialRowCluster(int RowIndex, double AnchorYMm, double BandBottomYMm, IReadOnlyList<ElementSnapshot> Elements)`**
и **`SpatialLevelClustering(Rows, Unpositioned)`** (`Models/SpatialRowCluster.cs`).

Пара `AnchorYMm` / `BandBottomYMm` — не декоративная: по ней предпросмотр рисует полосу ряда.
Это `max(lastElementY - tolerance, anchorY - 2*tolerance)`, то есть фактическая нижняя граница
отсечения, посчитанная по тому же правилу, по которому сортировщик решал, что элемент ещё «в ряду».

---

### 1.7. Модель 2D-сцены предпросмотра

| Тип | Файл | Роль |
| :--- | :--- | :--- |
| `PreviewLineKind` (enum, 12 значений) | `Models/PreviewLineKind.cs` | семантика отрезка: полоса/ось/граница/сторона, маршрут в ряду, перенос между рядами, стрелка, стартовый/обычный/конфликтный/read-only маркер, столбец сетки, штрих цифры |
| `PreviewSegment2D` (readonly record struct) | `Models/PreviewSegment2D.cs` | отрезок X1/Y1→X2/Y2 + `Kind` |
| `LevelPreviewLayer` | `Models/LevelPreviewLayer.cs` | слой одного уровня: габариты (`MinX/MaxX/MinY/MaxY`), `RowCount`, `ElementCount`, `Segments` |
| `ViewportPreviewScene` | `Models/ViewportPreviewScene.cs` | набор слоёв + `TotalSegments`, `MaxSegmentsBudget`, `IsSimplified`, `SimplificationNote`; статический `Empty`, свойство `IsEmpty` |

`PreviewLineKind` — это одновременно индекс в палитре DirectContext3D
(`PreviewColorPalette` строит массив ровно на 12 элементов). Добавление нового значения
без обновления палитры даст `IndexOutOfRange` при отрисовке — помнить при расширении.

---

## 2. Алгоритмы (`Domain/Services`)

### 2.1. `ITemplateParser` + `NumberingTemplateParser`

**Файл:** `Services/NumberingTemplateParser.cs` (196 строк).

Разбирает строку шаблона **посимвольно**, накапливая *все* ошибки, а не первую.

Грамматика:

```text
template  := ( literal | escape | level | sequence )*
literal   := любой символ кроме { и }
escape    := '{{' → '{'   |   '}}' → '}'
level     := '{' ('Уровень'|'Level') '}'          (без учёта регистра)
sequence  := '{' 'N' '}' | '{' 'N' ':' '0'{1,9} '}'
```

Ключевые детали реализации:

1. Внутри скобок `{` считается «вложенной скобкой» → ошибка и разбор прекращается.
2. Пустая подстановка `{}` → отдельная ошибка, разбор продолжается.
3. `Trim()` содержимого — `{ N }` валиден.
4. `{N:abc}` → ошибка формата; `{N:0000000000}` (10 нулей) → ошибка формата.
5. Неизвестный ключ → перечисление доступных подстановок в тексте ошибки.
6. В конце проверяется наличие хотя бы одного `SequenceToken`: шаблон без счётчика бессмысленен.
7. При любой ошибке возвращается `Template = null` (частично разобранный шаблон наружу не отдаётся).

**Кто использует:** `NumberingApplicationService.ComputePlan` (полный разбор при пересчёте),
`NumberingSettingsService.ValidateTemplate` (быстрая валидация без плана → мгновенная подсветка
поля в UI), тесты.

**Почему валидатор не отдельный:** парсер уже знает позиции символов, дублировать разбор ради
сообщений об ошибках было бы дороже.

---

### 2.2. `ISpatialSorter` + `RowClusterSpatialSorter`

**Файл:** `Services/RowClusterSpatialSorter.cs` (251 строка).

Два метода:

- `SortWithinLevel(elements, rowToleranceMm)` — плоский список в порядке нумерации;
  используется планировщиком.
- `ClusterWithinLevel(elements, rowToleranceMm)` — те же ряды, но как структура с границами
  (`SpatialRowCluster`); используется построителем предпросмотра, чтобы полосы совпадали с нумерацией.

Алгоритм (одинаковый в обоих методах):

1. Разделить на `positioned` / `unpositioned` (`SplitAndSort`).
2. `positioned` отсортировать сверху вниз: `Y↓`, при равенстве `X↑`, затем `Id↑`.
3. Один линейный проход, накопление текущего ряда:
   элемент остаётся в ряду, если одновременно
   `prevY - Y <= tolerance` **и** `anchorY - Y <= 2*tolerance`.
4. Ряд финализируется сортировкой слева направо: `X↑`, при равенстве `Y↓`, затем `Id↑`.
5. `unpositioned` дописываются в конец, отсортированные по `Id`.

Почему два условия в п.3:

- первое (`prevY - Y <= tolerance`) — «шаг» между соседями;
- второе (`anchorY - Y <= 2*tolerance`) — защита от «эффекта цепочки»: на лесенке с шагом 250 мм
  при допуске 500 мм элементы не уползают вниз бесконечно (см. тест
  `SortWithinLevel_StaircaseExceedingMaxRowSpan_SplitsRowToPreventChaining`).

Константа `MaxRowSpanFactor = 2.0` — публичная, чтобы её можно было объяснить в тестах/доках,
но менять её без пересмотра UX не стоит: полосы в предпросмотре рисуются по тем же правилам.

Отрицательный допуск приводится к 0 (`Math.Max(0, ...)`); при допуске 0 в ряд попадают только
элементы с одинаковым `Y` (в пределах 0).

**Кто использует:** `NumberingPlanner` (через `ISpatialSorter`), `ViewportPreviewBuilder`
(через `PreviewLevelLayoutCalculator`), тесты.

> Контрактная мелочь: при `elements.Count <= 1` метод возвращает **тот же** экземпляр списка,
> хотя XML-док обещает «новый отсортированный список». См. findings.

---

### 2.3. `INumberingPlanner` + `NumberingPlanner`

**Файл:** `Services/NumberingPlanner.cs` (238 строк). Самый важный класс для «почему такой номер».

`BuildPlan(allCategoryElements, scopedElements, template, conflictMode, rowToleranceMm = 500, startNumber = 1)`:

1. **Индекс занятых номеров вне охвата** (`outsideOccupied : Dictionary<string, List<long>>`,
   `OrdinalIgnoreCase`): по всем элементам категории, которых нет в `scopedIds`, с непустым
   `CurrentValue` (после `Trim()`). Это даёт `O(N)` вместо `O(N·M)`.
2. **Группировка по уровням** (`GroupAndOrderLevels`): ключ `(HasLevel, LevelId, DisplayLevelName)`;
   порядок групп — сначала «с уровнем», по возрастанию `LevelElevationMm`, затем без уровня
   (отметка `null` → `double.MaxValue`), при равенстве — по имени (`OrdinalIgnoreCase`).
3. Для каждой группы: `_spatialSorter.SortWithinLevel(...)`, счётчик = `max(1, startNumber)`,
   **сброс на каждом уровне**.
4. Для каждого элемента — `PlanSingleElement`:

   - `IsParameterReadOnly` → `ReadOnlySkipped`, `PlannedValue = CurrentValue` (то, что реально
     останется в модели), **счётчик всё равно инкрементируется**, в `Note` пишется
     `"<причина> (пропущен слот <значение>)"`. Это осознанное решение: номера соседей не «съезжают»,
     если коллега освободит рабочий набор.
   - иначе рендер по шаблону, инкремент счётчика;
   - если значение есть в `outsideOccupied` → `ConflictSkipped` (по умолчанию) или
     `ConflictAllowed`, `HasConflict = true`, `ConflictingOutsideElementIds`, `Note` с перечнем Id;
   - иначе `Unchanged` при `string.Equals(CurrentValue, plannedValue, Ordinal)`, иначе `WillUpdate`.

5. Подсчёт агрегатов и возврат `NumberingPlan`.

Важные нюансы, которые легко упустить:

- сравнение «уже правильный номер» — **регистрозависимое** (`Ordinal`), а конфликты —
  **регистронезависимые** (`OrdinalIgnoreCase`). Так и задумано: `д-01` и `Д-01` — конфликт,
  но регистр существующего значения не переписывается «ради регистра».
- `ConflictSkipped` тоже расходует слот счётчика (номер за элементом «закреплён»), из-за чего
  в плане возможны «дыры», а следующий элемент может снова попасть в конфликт.
- `plannedValue` при поиске в словаре **не тримится** — расхождение с построением индекса,
  если шаблон даёт пробелы по краям. См. findings.
- при пустом `scopedElements` возвращается пустой план без обращения к сортировщику.

**Кто использует:** `NumberingApplicationService.ComputePlan`, тесты.

---

### 2.4. `SpatialPointSelector` (static)

**Файл:** `Services/SpatialPointSelector.cs`.

`SelectTopLeft(IReadOnlyList<Point3D> points, double yEpsilonMm = 1.0)` — выбирает точку
с максимальным `Y`; если несколько точек в пределах `epsilon` по `Y` — самая левая (минимальный `X`),
при равенстве `X` — больший `Y`. Возвращает `null` для пустого входа.

Используется только стратегией `LocationExtractionStrategy.CurveTopLeft`
(адаптер Revit передаёт туда концы/тесселяцию кривой). Категории по умолчанию эту стратегию
не используют, но она оставлена как опция и покрыта тестами.

---

### 2.5. `ElementSearchFilter` (static)

**Файл:** `Services/ElementSearchFilter.cs`.

`Filter(elements, searchText)` — регистронезависимый поиск подстроки по четырём полям:
`Id`, `Name`, `DisplayLevelName`, `CurrentValue`. Пустой/`null` запрос возвращает **тот же**
список (без копирования — важно при 15 000 элементов). Запрос `Trim()`-ится.
`OrdinalIgnoreCase` — не `CurrentCulture`: поиск не должен зависеть от локали.

**Кто использует:** `NumberingApplicationService.ComputePlan` (поиск сужает охват **до**
планирования), тесты, бенчмарк.

---

### 2.6. `IViewportPreviewBuilder` + `ViewportPreviewBuilder`

**Файл:** `Services/ViewportPreviewBuilder.cs`.

Оркестратор построения сцены:

1. `PreviewLevelLayoutCalculator.PrepareLevels(plan.Items, tolerance)` — по уровням считает
   полосы, элементы в порядке нумерации, столбцы сетки, габариты, размеры маркеров
   и **точный бюджет сегментов** для каждой ступени детализации.
2. Суммирует бюджеты всех уровней → `PreviewDetailLevelSelector.Select(budget, totals)` выбирает
   максимальную ступень, которая влезает.
3. Для каждого уровня `PreviewLayerSegmentEmitter.EmitLayer(...)`, накопление `totalEmitted`,
   в режиме `TruncatedBands` — обрыв, когда бюджет исчерпан.
4. Возврат `ViewportPreviewScene` либо `Empty`.

`DefaultMaxTotalSegments = 12_000` (до 24 000 вершин — запас под 16-битный `IndexBuffer`).

Почему бюджет считается заранее, а не «рисуем и меряем»: сцена строится в фоновом потоке,
и нужно гарантировать верхнюю границу до передачи в Revit; при этом счётчики должны **точно**
совпадать с тем, что реально сгенерирует эмиттер (иначе бюджет «врёт»). Отсюда парные методы
`CountDashedSegments` ↔ `EmitDashedLine`, `CountNumberLabelSegments` ↔ `EmitNumber`.

---

### 2.7. `Services/Preview/` — внутренняя «кухня» предпросмотра

Все типы `internal` — это деталь реализации `ViewportPreviewBuilder`.

#### `PreviewLevelGeometry.cs`

Набор внутренних структур-контрактов:

| Тип | Роль |
| :--- | :--- |
| `PreviewDetailLevel` (enum 0…5) | ступени: `FullWithLabels`, `FullNoLabels`, `CompactMarkers`, `BandsAndPath`, `BandsOnly`, `TruncatedBands` |
| `PreviewBandGeometry(CenterY, TopY, BottomY)` | симметричная полоса ряда (`± tolerance/2`) |
| `PreviewOrderedElement(Planned, RowIndex, Position)` | элемент в окончательном порядке + номер ряда |
| `PreviewLayerBounds` | X полосы, Y рамки сетки, габариты слоя |
| `PreviewSizing` | адаптивные радиусы маркеров и размеры цифр |
| `PreviewSegmentBudget` | 9 счётчиков + `operator+` для суммирования по уровням |
| `PreparedPreviewLevel` | всё посчитанное для уровня до эмиссии |
| `PreviewDetailSelection` | выбранная ступень + `IsSimplified` + текст пояснения |

#### `PreviewLevelLayoutCalculator.cs` (408 строк)

- Константы: `MinBandPaddingMm=300`, `MaxBandPaddingMm=2000`, `SingleElementHalfWidthMm=500`,
  `MinPathSegmentLengthMm=1`, `MinArrowSegmentLengthMm=250`, `MaxBandDashes=40`,
  `MaxJumpDashes=32`, `MaxGridColumnsPerLevel=40`.
- `PrepareLevels` — группирует **только позиционированные** элементы по уровню (ключ как в
  планировщике: `HasLevel + LevelId + DisplayLevelName`), сохраняя порядок уровней из плана,
  затем `ClusterWithinLevel` и `PrepareLevel`.
- `PrepareLevel`:
  - полосы строятся по `ElementSnapshot.Position` (точка сортировки), а маркеры/цифры/столбцы/
    стрелки — по `EffectiveVisualCenter`;
  - `centerY = (rowMinY + rowMaxY)/2`; границы `topY = max(rowMax, centerY + t/2)`,
    `bottomY = min(rowMin, centerY - t/2)` — то есть полоса всегда включает свои элементы,
    даже если ряд «растянут» больше допуска; верхняя граница подрезается, чтобы не налезать
    на предыдущий ряд;
  - `ElevationMm` = отметка уровня, а если её нет — среднее `Z` визуальных центров;
  - `ComputeSizing`: радиус маркера `clamp(span*0.014, 180, 380)`, внешний радиус `×1.65`,
    цифры `×1.35` высотой и `×0.58` шириной;
  - `ComputeLayerBounds`: отступы по X (`4% span`, 300…2000 мм; для одного элемента 500 мм),
    по Y (`min(300, max(100, t/2))`), плюс запас под подписи и стартовый ромб;
  - `BuildGridColumnXs`: сортировка X визуальных центров и кластеризация с допуском
    `clamp(t*0.4, 150, 400)`, усреднение кластера, прореживание до 40 столбцов равномерной выборкой;
  - `ComputeLevelBudget`: точные счётчики — 5 отрезков на полосу (ось+2 границы+2 стороны),
    пунктиры границ, `2 + columns` на сетку, маршрут (сплошной и пунктирный для переносов),
    2 крыла стрелки на сегмент ≥ 250 мм, `6·n + 4` на ромбы, `2·n` на кресты,
    штрихи векторных цифр.

#### `PreviewDetailLevelSelector.cs`

Каскад `if` по убыванию детализации; первый вариант, чья оценка ≤ бюджета, выигрывает.
Пояснения для пользователя:

- `FullNoLabels` → «скрыты подписи номеров»;
- `CompactMarkers` → «без стрелок и подписей»;
- `BandsAndPath` → «только полосы и маршрут»;
- `BandsOnly` → «только полосы рядов»;
- `TruncatedBands` → «показана часть рядов».

#### `PreviewLayerSegmentEmitter.cs` (393 строки)

Собственно генерация `PreviewSegment2D`:

| Метод | Что рисует |
| :--- | :--- |
| `EmitBands` | осевая линия ряда + (при `tolerance > 0`) верхняя/нижняя границы (`± t/2`), пунктиром в `Full*`, сплошняком в компактных режимах, + 2 боковые замыкающие |
| `EmitGridColumns` | внешняя рамка области + вертикальные линии по `ColumnXs` |
| `EmitOrderPath` | ломаная по порядку элементов: внутри ряда сплошная (`OrderPathInRow`), переход на следующий ряд — пунктиром (`OrderPathRowJump`) в детальных режимах; стрелки при длине ≥ 250 мм |
| `EmitArrowHead` | два крыла стрелки в точке 62% (в ряду) / 52% (перенос) длины, длина крыла `clamp(len*0.14, 180, 420)` |
| `EmitDiamondMarkers` | ромб + перекрестие на каждом элементе; первый на уровне — ещё внешний ромб `MarkerStart` |
| `EmitCrossMarkers` | «крестик» из 2 отрезков (компактный режим) |
| `EmitOrderLabels` | векторные цифры 1,2,3… справа-сверху от маркера |
| `EmitTruncatedBands` | только осевые линии первых рядов, пока хватает остатка бюджета |
| `ResolveMarkerKind` | конфликт → `MarkerConflict`, read-only → `MarkerReadOnly`, первый → `MarkerStart`, иначе `MarkerNormal` |

#### `PreviewVectorFont.cs`

Сегментный шрифт 0–9: каждая цифра — 2…5 отрезков. `CountNumberLabelSegments` и `EmitDigit`
обязаны совпадать по количеству штрихов (это бюджет). Цифра «1» — 2 штриха, «8» — 5 и т.д.
`EmitNumber` раскладывает число по разрядам с шагом `width + spacing` от левого нижнего угла.

#### `PreviewGeometryPrimitives.cs`

- `Clamp` — свой, потому что `Math.Clamp` отсутствует в `net48`.
- `ComputeDashPattern` — подбирает длину штриха/шаг так, чтобы штрихов было не больше `maxDashes`.
- `CountDashedSegments` / `EmitDashedLine` — парные (счётчик повторяет цикл эмиттера 1:1).
- `AddDiamond` — 4 ребра ромба.

---

## 3. Как Domain покрыт тестами

| Файл тестов | Что фиксирует |
| :--- | :--- |
| `NumberingTemplateParserTests` | валидные шаблоны, `{level}/{n}` в нижнем регистре, `{{}}`, все виды синтаксических ошибок, пустой ввод |
| `SpatialPointSelectorTests` | верхняя-левая точка для вертикальных/горизонтальных/кривых, устойчивость к субмиллиметровому шуму |
| `RowClusterSpatialSorterTests` | порядок рядов и элементов, неразмещённые в конце, детерминизм при равных координатах, «волна», «лесенка», нулевой допуск |
| `NumberingPlannerTests` | сброс счётчика на уровне, порядок уровней и «Без уровня» в конце, конфликты и обе стратегии, сохранение слота read-only |
| `ViewportPreviewBuilderTests` | состав сегментов по видам, симметричные полосы, разделение `Position`/`VisualCenter`, 6 ступеней упрощения, 15 000 элементов, гибридный растянутый ряд |
| `ElementSearchFilterTests` | регистронезависимый поиск по всем полям |
| `PerformanceBenchmarkTests` | 15k: поиск < 250 мс, полный план < 1000 мс |

Подробнее — в [05-tests-and-build.md](05-tests-and-build.md).