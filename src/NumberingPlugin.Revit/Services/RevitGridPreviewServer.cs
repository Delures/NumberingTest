using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Revit.Compatibility;
using NumberingPlugin.Revit.Services.Preview;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// DirectContext3D-сервер для отрисовки полос рядов, маршрута нумерации и маркеров элементов
/// прямо во вьюпорте Revit без создания элементов модели и транзакций.
/// Координирует регистрацию, хранилище сцены, фильтрацию видов и кеш GPU-буферов.
/// </summary>
internal sealed class RevitGridPreviewServer : IDirectContext3DServer, IDisposable
{
    private static readonly Guid ServerGuid = new("D7A9C3F1-6C4E-4B18-9F83-2A6D5E0C4B12");

    private readonly IAppLogger _logger;
    private readonly PreviewSceneStore _sceneStore = new();
    private readonly PreviewBufferCache _bufferCache = new();
    private readonly DirectContext3DServerRegistrar _registrar;
    private bool _disposed;

    /// <summary>Создает экземпляр DirectContext3D-сервера с логгером для фиксации ошибок рендера и регистрации.</summary>
    public RevitGridPreviewServer(IAppLogger logger)
    {
        _logger = logger;
        _registrar = new DirectContext3DServerRegistrar(logger);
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

    /// <summary>Регистрирует сервер в <c>DirectContext3DService</c> и добавляет его в список активных серверов.</summary>
    public void Register() => _registrar.Register(this);

    /// <summary>Исключает сервер из активных серверов <c>DirectContext3DService</c> и снимает регистрацию.</summary>
    public void Unregister() => _registrar.Unregister(this);

    /// <summary>Потокобезопасно устанавливает новую сцену для указанного ключа документа и инкрементирует версию.</summary>
    public void SetScene(string documentKey, ViewportPreviewScene scene) =>
        _sceneStore.SetScene(documentKey, scene);

    /// <summary>Потокобезопасно очищает текущую сцену.</summary>
    public void Clear() => _sceneStore.Clear();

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

            PreviewSceneSnapshot state = _sceneStore.GetSnapshot();
            return RevitPreviewViewResolver.TryResolveApplicableLayers(dBView, state, out _, out _);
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

            PreviewSceneSnapshot state = _sceneStore.GetSnapshot();
            if (!RevitPreviewViewResolver.TryResolveApplicableLayers(dBView, state, out var layers, out double planRenderZ))
            {
                return new Outline(XYZ.Zero, XYZ.Zero);
            }

            return RevitPreviewViewResolver.ComputeBoundingBox(dBView, layers, planRenderZ);
        }
        catch
        {
            return new Outline(XYZ.Zero, XYZ.Zero);
        }
    }

    /// <summary>
    /// Выполняет отрисовку линий сетки на графическом потоке Revit, делегируя пересборку
    /// и отправку буферов в <see cref="PreviewBufferCache"/>.
    /// </summary>
    public void RenderScene(View dBView, DisplayStyle displayStyle)
    {
        if (_disposed || DrawContext.IsInterrupted() || dBView is null || !dBView.IsValidObject)
        {
            return;
        }

        try
        {
            PreviewSceneSnapshot state = _sceneStore.GetSnapshot();
            if (!RevitPreviewViewResolver.TryResolveApplicableLayers(dBView, state, out var layers, out double planRenderZ))
            {
                return;
            }

            bool isPlan = dBView is ViewPlan;
            long viewId = dBView.Id.GetIdValue();
            long renderZQuantized = isPlan ? (long)Math.Round(planRenderZ * 10_000.0) : long.MinValue;

            _bufferCache.RenderView(viewId, state.Version, renderZQuantized, layers, isPlan, planRenderZ);
        }
        catch (Exception ex)
        {
            _logger.Error("Ошибка отрисовки DirectContext3D предпросмотра сетки.", ex);
        }
    }

    /// <summary>Очищает сцену и освобождает все кешированные DirectContext3D-буферы.</summary>
    public void Dispose()
    {
        _disposed = true;
        Clear();
        _bufferCache.Dispose();
    }
}
