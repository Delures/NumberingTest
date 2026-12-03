using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using NumberingPlugin.Application.Abstractions;

namespace NumberingPlugin.Revit.Services.Preview;

/// <summary>
/// Управляет регистрацией и активацией <see cref="IDirectContext3DServer"/> в службе
/// <c>DirectContext3DService</c>, сохраняя активные серверы других плагинов.
/// </summary>
internal sealed class DirectContext3DServerRegistrar
{
    private readonly IAppLogger _logger;
    private bool _isRegistered;

    /// <summary>Создает регистратор с логгером для фиксации предупреждений.</summary>
    public DirectContext3DServerRegistrar(IAppLogger logger)
    {
        _logger = logger;
    }

    /// <summary>Регистрирует сервер и добавляет его идентификатор в список активных мультисерверов.</summary>
    public void Register(IDirectContext3DServer server)
    {
        if (_isRegistered)
        {
            return;
        }

        if (ExternalServiceRegistry.GetService(server.GetServiceId()) is not MultiServerService service)
        {
            _logger.Warning("DirectContext3DService недоступен; предпросмотр сетки во вьюпорте отключен.");
            return;
        }

        Guid serverId = server.GetServerId();
        if (!service.IsRegisteredServerId(serverId))
        {
            service.AddServer(server);
        }

        IList<Guid> activeIds = service.GetActiveServerIds();
        var updatedIds = new List<Guid>(activeIds.Count + 1);
        bool alreadyActive = false;
        for (int i = 0; i < activeIds.Count; i++)
        {
            updatedIds.Add(activeIds[i]);
            if (activeIds[i] == serverId)
            {
                alreadyActive = true;
            }
        }

        if (!alreadyActive)
        {
            updatedIds.Add(serverId);
            service.SetActiveServers(updatedIds);
        }

        _isRegistered = true;
    }

    /// <summary>Исключает сервер из активного списка и удаляет его регистрацию при выгрузке плагина.</summary>
    public void Unregister(IDirectContext3DServer server)
    {
        if (!_isRegistered)
        {
            return;
        }

        try
        {
            if (ExternalServiceRegistry.GetService(server.GetServiceId()) is MultiServerService service)
            {
                Guid serverId = server.GetServerId();
                IList<Guid> activeIds = service.GetActiveServerIds();
                var updatedIds = new List<Guid>(activeIds.Count);
                bool changed = false;

                for (int i = 0; i < activeIds.Count; i++)
                {
                    if (activeIds[i] == serverId)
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

                if (service.IsRegisteredServerId(serverId))
                {
                    service.RemoveServer(serverId);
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
}
