using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Revit.Services.Preview;

/// <summary>Неизменяемый снимок состояния сцены, защищенный <see cref="PreviewSceneStore"/>.</summary>
internal sealed record PreviewSceneSnapshot(long Version, string? DocumentKey, ViewportPreviewScene Scene);

/// <summary>
/// Потокобезопасное версионированное хранилище активной 2D-сцены предпросмотра для
/// передачи между UI/ExternalEvent-потоками и графическим потоком DirectContext3D.
/// </summary>
internal sealed class PreviewSceneStore
{
    private readonly object _stateLock = new();
    private PreviewSceneSnapshot _state = new(0, null, ViewportPreviewScene.Empty);

    /// <summary>Устанавливает новую сцену для указанного ключа документа и инкрементирует версию.</summary>
    public void SetScene(string documentKey, ViewportPreviewScene scene)
    {
        lock (_stateLock)
        {
            _state = new PreviewSceneSnapshot(_state.Version + 1, documentKey, scene);
        }
    }

    /// <summary>Переводит хранилище в пустое состояние и инкрементирует версию (если сцена еще не пуста).</summary>
    public void Clear()
    {
        lock (_stateLock)
        {
            if (_state.Scene.IsEmpty && _state.DocumentKey is null)
            {
                return;
            }

            _state = new PreviewSceneSnapshot(_state.Version + 1, null, ViewportPreviewScene.Empty);
        }
    }

    /// <summary>Возвращает потокобезопасный снимок текущего состояния сцены.</summary>
    public PreviewSceneSnapshot GetSnapshot()
    {
        lock (_stateLock)
        {
            return _state;
        }
    }
}
