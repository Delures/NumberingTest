using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Revit.Services.Preview;

/// <summary>
/// Кеширует GPU-буферы DirectContext3D по <c>View.Id</c>, версии сцены и квантованной отметке Z,
/// упаковывает сегменты чанками до <see cref="MaxSegmentsPerBuffer"/> линий и отправляет их на отрисовку.
/// </summary>
internal sealed class PreviewBufferCache : IDisposable
{
    private const int MaxSegmentsPerBuffer = 25_000;

    private readonly object _renderLock = new();
    private readonly Dictionary<long, CachedViewBuffers> _viewBuffers = new();
    private bool _disposed;

    /// <summary>
    /// Перестраивает при необходимости GPU-буферы для вида <paramref name="viewId"/>
    /// и отправляет все чанки в текущий кадр <see cref="DrawContext"/>.
    /// </summary>
    public void RenderView(
        long viewId,
        long version,
        long renderZQuantized,
        IReadOnlyList<LevelPreviewLayer> layers,
        bool isPlan,
        double planRenderZ)
    {
        lock (_renderLock)
        {
            if (_disposed)
            {
                return;
            }

            EvictStaleVersionBuffers(version);

            if (!_viewBuffers.TryGetValue(viewId, out var cached)
                || cached.Version != version
                || cached.RenderZQuantized != renderZQuantized)
            {
                cached?.Dispose();
                cached = BuildBuffersForView(version, renderZQuantized, layers, isPlan, planRenderZ);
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
        IReadOnlyList<LevelPreviewLayer> layers,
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
            double zFeet = isPlan
                ? planRenderZ
                : layer.ElevationMm * RevitPreviewViewResolver.MmToFeet + RevitPreviewViewResolver.ThreeDZOffsetFeet;
            for (int s = 0; s < layer.Segments.Count; s++)
            {
                flattened.Add((layer.Segments[s], zFeet));
            }
        }

        var palette = PreviewColorPalette.Create();
        var chunks = new List<RenderBufferChunk>();

        try
        {
            for (int offset = 0; offset < flattened.Count; offset += MaxSegmentsPerBuffer)
            {
                int chunkSegments = Math.Min(MaxSegmentsPerBuffer, flattened.Count - offset);
                chunks.Add(CreateChunk(flattened, offset, chunkSegments, palette));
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

    /// <summary>Создает один GPU-чанк линий из диапазона <paramref name="flattened"/>.</summary>
    private static RenderBufferChunk CreateChunk(
        List<(PreviewSegment2D Segment, double ZFeet)> flattened,
        int offset,
        int chunkSegments,
        ColorWithTransparency[] palette)
    {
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
                    new XYZ(
                        seg.StartXMm * RevitPreviewViewResolver.MmToFeet,
                        seg.StartYMm * RevitPreviewViewResolver.MmToFeet,
                        zFeet),
                    color));
                vStream.AddVertex(new VertexPositionColored(
                    new XYZ(
                        seg.EndXMm * RevitPreviewViewResolver.MmToFeet,
                        seg.EndYMm * RevitPreviewViewResolver.MmToFeet,
                        zFeet),
                    color));

                int baseVertex = i * 2;
                iStream.AddLine(new IndexLine(baseVertex, baseVertex + 1));
            }

            vb.Unmap();
            ib.Unmap();

            format = new VertexFormat(VertexFormatBits.PositionColored);
            effect = new EffectInstance(VertexFormatBits.PositionColored);

            return new RenderBufferChunk(vb, vertexCount, ib, indexCount, chunkSegments, format, effect);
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

    /// <summary>Освобождает все кешированные DirectContext3D-буферы.</summary>
    public void Dispose()
    {
        lock (_renderLock)
        {
            _disposed = true;
            foreach (var buffer in _viewBuffers.Values)
            {
                buffer.Dispose();
            }
            _viewBuffers.Clear();
        }
    }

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
