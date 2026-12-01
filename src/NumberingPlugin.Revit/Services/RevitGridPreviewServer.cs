using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Revit.Compatibility;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// DirectContext3D-сервер для отрисовки полос рядов, маршрута нумерации и маркеров элементов
/// прямо во вьюпорте Revit без создания элементов модели и транзакций.
/// </summary>
/// <remarks>
/// Регистрируется как мультисервер службы <c>DirectContext3DService</c> на время работы плагина.
/// Поддерживает планы (<c>ViewPlan</c>) с расчетом отметки Z внутри <c>PlanViewRange</c> и 3D-виды (<c>View3D</c>).
/// GPU-буферы кешируются по <c>View.Id</c> и версии сцены, автоматически освобождаются на графическом потоке
/// при смене сцены и разбиваются на чанки для соблюдения 16-битного лимита <c>IndexBuffer</c>.
/// </remarks>
internal sealed class RevitGridPreviewServer : IDirectContext3DServer, IDisposable
{
    private static readonly Guid ServerGuid = new("D7A9C3F1-6C4E-4B18-9F83-2A6D5E0C4B12");
    private const double MmToFeet = 1.0 / 304.8;
    private const double ThreeDZOffsetFeet = 150.0 * MmToFeet;
    private const int MaxSegmentsPerBuffer = 25_000;

    private readonly IAppLogger _logger;
    private readonly object _stateLock = new();
    private readonly object _renderLock = new();
    private readonly Dictionary<long, CachedViewBuffers> _viewBuffers = new();

    private PreviewState _state = new(0, null, ViewportPreviewScene.Empty);
    private bool _isRegistered;
    private bool _disposed;

    /// <summary>Создает экземпляр DirectContext3D-сервера с логгером для фиксации ошибок рендера и регистрации.</summary>
    public RevitGridPreviewServer(IAppLogger logger)
    {
        _logger = logger;
    }

    /// <summary>Уникальный постоянный идентификатор сервера в <c>ExternalServiceRegistry</c>.</summary>
    public Guid GetServerId() => ServerGuid;

    /// <summary>Идентификатор встроенной службы DirectContext3D в Revit.</summary>
    public ExternalServiceId GetServiceId() => ExternalServices.BuiltInExternalServices.DirectContext3DService;

    /// <summary>Отображаемое имя сервера в списке внешних служб Revit.</summary>
    public string GetName() => "NumberingPlugin Grid Preview";

    /// <summary>Идентификатор поставщика внешней службы.</summary>
    public string GetVendorId() => "NumberingPlugin";

    /// <summary>Описание назначения сервера для внешней службы Revit.</summary>
    public string GetDescription() => "Предпросмотр полос рядов и порядка нумерации элементов во вьюпорте";

    /// <summary>Идентификатор приложения-источника графики DirectContext3D.</summary>
    public string GetApplicationId() => "NumberingPlugin";

    /// <summary>Идентификатор источника данных (не используется, возвращается пустая строка).</summary>
    public string GetSourceId() => string.Empty;

    /// <summary>false — сервер не использует выбор/ручки (handles) отдельных графических примитивов.</summary>
    public bool UsesHandles() => false;

    /// <summary>false — вся сетка непрозрачна и отрисовывается в основном проходе.</summary>
    public bool UseInTransparentPass(View dBView) => false;

    /// <summary>
    /// Регистрирует сервер в <c>DirectContext3DService</c> и добавляет его <see cref="ServerGuid"/>
    /// в список активных серверов, не затирая серверы других плагинов.
    /// </summary>
    public void Register()
    {
        if (_isRegistered)
        {
            return;
        }

        if (ExternalServiceRegistry.GetService(GetServiceId()) is not MultiServerService service)
        {
            _logger.Warning("DirectContext3DService недоступен; предпросмотр сетки во вьюпорте отключен.");
            return;
        }

        if (!service.IsRegisteredServerId(ServerGuid))
        {
            service.AddServer(this);
        }

        IList<Guid> activeIds = service.GetActiveServerIds();
        var updatedIds = new List<Guid>(activeIds.Count + 1);
        bool alreadyActive = false;
        for (int i = 0; i < activeIds.Count; i++)
        {
            updatedIds.Add(activeIds[i]);
            if (activeIds[i] == ServerGuid)
            {
                alreadyActive = true;
            }
        }

        if (!alreadyActive)
        {
            updatedIds.Add(ServerGuid);
            service.SetActiveServers(updatedIds);
        }

        _isRegistered = true;
    }

    /// <summary>
    /// Исключает <see cref="ServerGuid"/> из активных серверов <c>DirectContext3DService</c>
    /// (сохраняя остальные серверы) и удаляет регистрацию при выгрузке плагина.
    /// </summary>
    public void Unregister()
    {
        if (!_isRegistered)
        {
            return;
        }

        try
        {
            if (ExternalServiceRegistry.GetService(GetServiceId()) is MultiServerService service)
            {
                IList<Guid> activeIds = service.GetActiveServerIds();
                var updatedIds = new List<Guid>(activeIds.Count);
                bool changed = false;
                for (int i = 0; i < activeIds.Count; i++)
                {
                    if (activeIds[i] == ServerGuid)
                    {
                        changed = true;
                    }
                    else
                    {
                        updatedIds.Add(activeIds[i]);
                    }
                }

                if (changed)
                {
                    service.SetActiveServers(updatedIds);
                }

                if (service.IsRegisteredServerId(ServerGuid))
                {
                    service.RemoveServer(ServerGuid);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"Ошибка снятия регистрации DirectContext3D-сервера: {ex.Message}");
        }
        finally
        {
            _isRegistered = false;
        }
    }

    /// <summary>Потокобезопасно устанавливает новую сцену для указанного ключа документа и инкрементирует версию.</summary>
    public void SetScene(string documentKey, ViewportPreviewScene scene)
    {
        lock (_stateLock)
        {
            _state = new PreviewState(_state.Version + 1, documentKey, scene);
        }
    }

    /// <summary>Потокобезопасно очищает текущую сцену (переводит сервер в пустое состояние и инкрементирует версию).</summary>
    public void Clear()
    {
        lock (_stateLock)
        {
            if (_state.Scene.IsEmpty && _state.DocumentKey is null)
            {
                return;
            }

            _state = new PreviewState(_state.Version + 1, null, ViewportPreviewScene.Empty);
        }
    }

    /// <summary>
    /// Проверяет, нужно ли отрисовывать сетку на виде <paramref name="dBView"/>:
    /// вид не является шаблоном, принадлежит документу текущей сцены, имеет поддерживаемый тип
    /// и содержит хотя бы один применимый слой уровня.
    /// </summary>
    public bool CanExecute(View dBView)
    {
        try
        {
            if (_disposed || dBView is null || !dBView.IsValidObject || dBView.IsTemplate)
            {
                return false;
            }

            PreviewState state = GetStateSnapshot();
            return HasApplicableLayers(dBView, state, out _, out _);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Возвращает 3D-габариты (<see cref="Outline"/> в футах) всех применимых слоев на данном виде для отсечения сцены Revit.</summary>
    public Outline GetBoundingBox(View dBView)
    {
        try
        {
            if (_disposed || dBView is null || !dBView.IsValidObject)
            {
                return new Outline(XYZ.Zero, XYZ.Zero);
            }

            PreviewState state = GetStateSnapshot();
            if (!HasApplicableLayers(dBView, state, out var layers, out double planRenderZ))
            {
                return new Outline(XYZ.Zero, XYZ.Zero);
            }

            bool isPlan = dBView is ViewPlan;
            double minX = double.MaxValue;
            double maxX = double.MinValue;
            double minY = double.MaxValue;
            double maxY = double.MinValue;
            double minZ = double.MaxValue;
            double maxZ = double.MinValue;

            for (int i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                double x0 = layer.MinXMm * MmToFeet;
                double x1 = layer.MaxXMm * MmToFeet;
                double y0 = layer.MinYMm * MmToFeet;
                double y1 = layer.MaxYMm * MmToFeet;
                double z = isPlan ? planRenderZ : layer.ElevationMm * MmToFeet + ThreeDZOffsetFeet;

                if (x0 < minX) minX = x0;
                if (x1 > maxX) maxX = x1;
                if (y0 < minY) minY = y0;
                if (y1 > maxY) maxY = y1;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
            }

            if (minX > maxX)
            {
                return new Outline(XYZ.Zero, XYZ.Zero);
            }

            return new Outline(
                new XYZ(minX - 0.5, minY - 0.5, minZ - 0.5),
                new XYZ(maxX + 0.5, maxY + 0.5, maxZ + 0.5));
        }
        catch
        {
            return new Outline(XYZ.Zero, XYZ.Zero);
        }
    }

    /// <summary>
    /// Выполняет отрисовку линий сетки на графическом потоке Revit: перестраивает GPU-буферы
    /// при смене версии сцены или отметки <c>ViewRange</c> и отправляет все чанки через <c>DrawContext.FlushBuffer</c>.
    /// </summary>
    public void RenderScene(View dBView, DisplayStyle displayStyle)
    {
        if (_disposed || DrawContext.IsInterrupted() || dBView is null || !dBView.IsValidObject)
        {
            return;
        }

        try
        {
            PreviewState state = GetStateSnapshot();
            if (!HasApplicableLayers(dBView, state, out var layers, out double planRenderZ))
            {
                return;
            }

            bool isPlan = dBView is ViewPlan;
            long viewId = dBView.Id.GetIdValue();
            long renderZQuantized = isPlan ? (long)Math.Round(planRenderZ * 10_000.0) : long.MinValue;

            lock (_renderLock)
            {
                if (_disposed)
                {
                    return;
                }

                EvictStaleVersionBuffers(state.Version);

                if (!_viewBuffers.TryGetValue(viewId, out var cached)
                    || cached.Version != state.Version
                    || cached.RenderZQuantized != renderZQuantized)
                {
                    cached?.Dispose();
                    cached = BuildBuffersForView(state.Version, renderZQuantized, layers, isPlan, planRenderZ);
                    _viewBuffers[viewId] = cached;
                }

                for (int i = 0; i < cached.Chunks.Count; i++)
                {
                    if (DrawContext.IsInterrupted())
                    {
                        return;
                    }

                    var chunk = cached.Chunks[i];
                    DrawContext.FlushBuffer(
                        chunk.VertexBuffer,
                        chunk.VertexCount,
                        chunk.IndexBuffer,
                        chunk.IndexCount,
                        chunk.Format,
                        chunk.Effect,
                        PrimitiveType.LineList,
                        0,
                        chunk.SegmentCount);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Ошибка отрисовки DirectContext3D предпросмотра сетки.", ex);
        }
    }

    /// <summary>Возвращает потокобезопасный снимок текущего состояния сцены под <c>_stateLock</c>.</summary>
    private PreviewState GetStateSnapshot()
    {
        lock (_stateLock)
        {
            return _state;
        }
    }

    /// <summary>
    /// Отбирает слои сцены, применимые к данному виду: для <see cref="ViewPlan"/> — только слой уровня
    /// <c>GenLevel</c> (с расчетом Z внутри <c>ViewRange</c>), для <see cref="View3D"/> — все непустые слои.
    /// </summary>
    private static bool HasApplicableLayers(
        View dBView,
        PreviewState state,
        out List<LevelPreviewLayer> applicableLayers,
        out double planRenderZ)
    {
        applicableLayers = new List<LevelPreviewLayer>();
        planRenderZ = 0.0;

        if (state.Scene.IsEmpty || string.IsNullOrEmpty(state.DocumentKey))
        {
            return false;
        }

        if (!IsSupportedViewType(dBView.ViewType))
        {
            return false;
        }

        Document? doc = dBView.Document;
        if (doc is null || !doc.IsValidObject || !string.Equals(doc.GetDocumentKey(), state.DocumentKey, StringComparison.Ordinal))
        {
            return false;
        }

        if (dBView is ViewPlan viewPlan)
        {
            Level? genLevel = viewPlan.GenLevel;
            if (genLevel is null)
            {
                return false;
            }

            long levelId = genLevel.Id.GetIdValue();
            for (int i = 0; i < state.Scene.Layers.Count; i++)
            {
                var layer = state.Scene.Layers[i];
                if (layer.LevelId == levelId && layer.Segments.Count > 0)
                {
                    applicableLayers.Add(layer);
                }
            }

            if (applicableLayers.Count == 0)
            {
                return false;
            }

            planRenderZ = ComputePlanRenderZFeet(viewPlan, applicableLayers[0].ElevationMm * MmToFeet);
            return true;
        }

        if (dBView is View3D)
        {
            for (int i = 0; i < state.Scene.Layers.Count; i++)
            {
                var layer = state.Scene.Layers[i];
                if (layer.Segments.Count > 0)
                {
                    applicableLayers.Add(layer);
                }
            }

            return applicableLayers.Count > 0;
        }

        return false;
    }

    /// <summary>Фильтрует поддерживаемые типы видов: планы (этажей, потолков, зон, конструктивные) и 3D-виды.</summary>
    private static bool IsSupportedViewType(ViewType viewType) =>
        viewType is ViewType.FloorPlan
            or ViewType.CeilingPlan
            or ViewType.AreaPlan
            or ViewType.EngineeringPlan
            or ViewType.ThreeD;

    /// <summary>
    /// Вычисляет Z-координату отрисовки на плане в футах внутри видимого диапазона <see cref="PlanViewRange"/>:
    /// для обычных планов — строго выше <c>CutPlane</c> (в сторону <c>TopClipPlane</c>), чтобы линии, маркеры
    /// и стрелки не перекрывались заливкой рассечённых стен; для планов потолков — чуть ниже <c>CutPlane</c>.
    /// </summary>
    private static double ComputePlanRenderZFeet(ViewPlan viewPlan, double fallbackLevelElevationFt)
    {
        double baseElevation = viewPlan.GenLevel?.Elevation ?? fallbackLevelElevationFt;
        using PlanViewRange? viewRange = viewPlan.GetViewRange();
        if (viewRange is null || !viewRange.IsValidObject)
        {
            return baseElevation + 1500.0 * MmToFeet;
        }

        Document doc = viewPlan.Document;
        bool hasCut = TryResolvePlaneZFeet(doc, viewPlan, viewRange, PlanViewPlane.CutPlane, out double cutZ);
        bool hasBottom = TryResolvePlaneZFeet(doc, viewPlan, viewRange, PlanViewPlane.BottomClipPlane, out double bottomZ);
        bool hasTop = TryResolvePlaneZFeet(doc, viewPlan, viewRange, PlanViewPlane.TopClipPlane, out double topZ);

        if (viewPlan.ViewType == ViewType.CeilingPlan)
        {
            if (hasCut && hasBottom && cutZ > bottomZ + 0.02)
            {
                return cutZ - Math.Min(0.5, (cutZ - bottomZ) * 0.35);
            }

            if (hasCut)
            {
                return cutZ - 0.08;
            }

            if (hasBottom)
            {
                return bottomZ + 0.15;
            }

            return baseElevation + 300.0 * MmToFeet;
        }

        if (hasCut && hasTop && topZ > cutZ + 0.02)
        {
            return cutZ + Math.Min(0.5, (topZ - cutZ) * 0.35);
        }

        if (hasCut)
        {
            return cutZ + 0.08;
        }

        if (hasTop)
        {
            return topZ - 0.15;
        }

        return baseElevation + 1500.0 * MmToFeet;
    }

    /// <summary>Разрешает абсолютную отметку заданной плоскости <see cref="PlanViewPlane"/> в футах (с учетом <c>Current</c> и явного уровня).</summary>
    private static bool TryResolvePlaneZFeet(
        Document doc,
        ViewPlan viewPlan,
        PlanViewRange viewRange,
        PlanViewPlane plane,
        out double zFeet)
    {
        ElementId levelId = viewRange.GetLevelId(plane);
        if (levelId == ElementId.InvalidElementId
            || levelId == PlanViewRange.Unlimited
            || levelId == PlanViewRange.LevelAbove
            || levelId == PlanViewRange.LevelBelow)
        {
            zFeet = 0.0;
            return false;
        }

        Level? level = levelId == PlanViewRange.Current
            ? viewPlan.GenLevel
            : doc.GetElement(levelId) as Level;

        if (level is null)
        {
            zFeet = 0.0;
            return false;
        }

        zFeet = level.Elevation + viewRange.GetOffset(plane);
        return true;
    }

    /// <summary>Освобождает кешированные GPU-буферы прошлых версий (включая уже закрытые виды).</summary>
    private void EvictStaleVersionBuffers(long currentVersion)
    {
        if (_viewBuffers.Count == 0)
        {
            return;
        }

        List<long>? staleIds = null;
        foreach (var pair in _viewBuffers)
        {
            if (pair.Value.Version != currentVersion)
            {
                staleIds ??= new List<long>();
                staleIds.Add(pair.Key);
            }
        }

        if (staleIds is null)
        {
            return;
        }

        for (int i = 0; i < staleIds.Count; i++)
        {
            long id = staleIds[i];
            _viewBuffers[id].Dispose();
            _viewBuffers.Remove(id);
        }
    }

    /// <summary>
    /// Упаковывает все применимые сегменты в <see cref="VertexBuffer"/> и <see cref="IndexBuffer"/>
    /// чанками не более <see cref="MaxSegmentsPerBuffer"/> линий с общей палитрой цветов.
    /// </summary>
    private static CachedViewBuffers BuildBuffersForView(
        long version,
        long renderZQuantized,
        List<LevelPreviewLayer> layers,
        bool isPlan,
        double planRenderZ)
    {
        int totalSegments = 0;
        for (int i = 0; i < layers.Count; i++)
        {
            totalSegments += layers[i].Segments.Count;
        }

        var flattened = new List<(PreviewSegment2D Segment, double ZFeet)>(totalSegments);
        for (int i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            double zFeet = isPlan ? planRenderZ : layer.ElevationMm * MmToFeet + ThreeDZOffsetFeet;
            for (int s = 0; s < layer.Segments.Count; s++)
            {
                flattened.Add((layer.Segments[s], zFeet));
            }
        }

        var palette = CreateColorPalette();
        var chunks = new List<RenderBufferChunk>();

        try
        {
            for (int offset = 0; offset < flattened.Count; offset += MaxSegmentsPerBuffer)
            {
                int chunkSegments = Math.Min(MaxSegmentsPerBuffer, flattened.Count - offset);
                int vertexCount = chunkSegments * 2;
                int vertexBufferSize = vertexCount * VertexPositionColored.GetSizeInFloats();
                int indexCount = chunkSegments * IndexLine.GetSizeInShortInts();

                VertexBuffer? vb = null;
                IndexBuffer? ib = null;
                VertexFormat? format = null;
                EffectInstance? effect = null;

                try
                {
                    vb = new VertexBuffer(vertexBufferSize);
                    vb.Map(vertexBufferSize);
                    VertexStreamPositionColored vStream = vb.GetVertexStreamPositionColored();

                    ib = new IndexBuffer(indexCount);
                    ib.Map(indexCount);
                    IndexStreamLine iStream = ib.GetIndexStreamLine();

                    for (int i = 0; i < chunkSegments; i++)
                    {
                        var (seg, zFeet) = flattened[offset + i];
                        ColorWithTransparency color = palette[(int)seg.Kind];

                        vStream.AddVertex(new VertexPositionColored(
                            new XYZ(seg.StartXMm * MmToFeet, seg.StartYMm * MmToFeet, zFeet),
                            color));
                        vStream.AddVertex(new VertexPositionColored(
                            new XYZ(seg.EndXMm * MmToFeet, seg.EndYMm * MmToFeet, zFeet),
                            color));

                        int baseVertex = i * 2;
                        iStream.AddLine(new IndexLine(baseVertex, baseVertex + 1));
                    }

                    vb.Unmap();
                    ib.Unmap();

                    format = new VertexFormat(VertexFormatBits.PositionColored);
                    effect = new EffectInstance(VertexFormatBits.PositionColored);

                    chunks.Add(new RenderBufferChunk(vb, vertexCount, ib, indexCount, chunkSegments, format, effect));
                }
                catch
                {
                    vb?.Dispose();
                    ib?.Dispose();
                    format?.Dispose();
                    effect?.Dispose();
                    throw;
                }
            }

            return new CachedViewBuffers(version, renderZQuantized, chunks);
        }
        catch
        {
            for (int i = 0; i < chunks.Count; i++)
            {
                chunks[i].Dispose();
            }
            throw;
        }
        finally
        {
            for (int i = 0; i < palette.Length; i++)
            {
                palette[i]?.Dispose();
            }
        }
    }

    /// <summary>Создает разовую палитру из 12 непрозрачных цветов (<c>transparency = 0</c>) по всем <see cref="PreviewLineKind"/>.</summary>
    private static ColorWithTransparency[] CreateColorPalette()
    {
        var palette = new ColorWithTransparency[12];
        palette[(int)PreviewLineKind.RowBandTop] = new ColorWithTransparency(37, 99, 235, 0);
        palette[(int)PreviewLineKind.RowBandBottom] = new ColorWithTransparency(96, 165, 250, 0);
        palette[(int)PreviewLineKind.RowBandSide] = new ColorWithTransparency(147, 197, 253, 0);
        palette[(int)PreviewLineKind.OrderPathInRow] = new ColorWithTransparency(234, 88, 12, 0);
        palette[(int)PreviewLineKind.OrderPathRowJump] = new ColorWithTransparency(249, 115, 22, 0);
        palette[(int)PreviewLineKind.OrderArrow] = new ColorWithTransparency(194, 65, 12, 0);
        palette[(int)PreviewLineKind.MarkerStart] = new ColorWithTransparency(22, 163, 74, 0);
        palette[(int)PreviewLineKind.MarkerNormal] = new ColorWithTransparency(15, 118, 110, 0);
        palette[(int)PreviewLineKind.MarkerConflict] = new ColorWithTransparency(220, 38, 38, 0);
        palette[(int)PreviewLineKind.MarkerReadOnly] = new ColorWithTransparency(217, 119, 6, 0);
        palette[(int)PreviewLineKind.GridColumn] = new ColorWithTransparency(191, 219, 254, 0);
        palette[(int)PreviewLineKind.OrderLabel] = new ColorWithTransparency(15, 23, 42, 0);
        return palette;
    }

    /// <summary>Очищает сцену и освобождает все кешированные DirectContext3D-буферы.</summary>
    public void Dispose()
    {
        _disposed = true;
        Clear();

        lock (_renderLock)
        {
            foreach (var buffer in _viewBuffers.Values)
            {
                buffer.Dispose();
            }
            _viewBuffers.Clear();
        }
    }

    /// <summary>Неизменяемый снимок состояния сцены, защищенный <c>_stateLock</c>.</summary>
    private sealed record PreviewState(long Version, string? DocumentKey, ViewportPreviewScene Scene);

    /// <summary>Кеш скомпилированных чанков буферов для одного вида Revit и конкретной версии сцены/высоты.</summary>
    private sealed class CachedViewBuffers : IDisposable
    {
        public long Version { get; }
        public long RenderZQuantized { get; }
        public List<RenderBufferChunk> Chunks { get; }

        public CachedViewBuffers(long version, long renderZQuantized, List<RenderBufferChunk> chunks)
        {
            Version = version;
            RenderZQuantized = renderZQuantized;
            Chunks = chunks;
        }

        public void Dispose()
        {
            for (int i = 0; i < Chunks.Count; i++)
            {
                Chunks[i].Dispose();
            }
        }
    }

    /// <summary>Один GPU-чанк линий DirectContext3D (до 25 000 отрезков / 50 000 вершин) и его формат/эффект.</summary>
    private sealed class RenderBufferChunk : IDisposable
    {
        public VertexBuffer VertexBuffer { get; }
        public int VertexCount { get; }
        public IndexBuffer IndexBuffer { get; }
        public int IndexCount { get; }
        public int SegmentCount { get; }
        public VertexFormat Format { get; }
        public EffectInstance Effect { get; }

        public RenderBufferChunk(
            VertexBuffer vertexBuffer,
            int vertexCount,
            IndexBuffer indexBuffer,
            int indexCount,
            int segmentCount,
            VertexFormat format,
            EffectInstance effect)
        {
            VertexBuffer = vertexBuffer;
            VertexCount = vertexCount;
            IndexBuffer = indexBuffer;
            IndexCount = indexCount;
            SegmentCount = segmentCount;
            Format = format;
            Effect = effect;
        }

        public void Dispose()
        {
            Effect.Dispose();
            Format.Dispose();
            IndexBuffer.Dispose();
            VertexBuffer.Dispose();
        }
    }
}
