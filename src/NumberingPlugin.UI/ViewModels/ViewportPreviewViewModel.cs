using CommunityToolkit.Mvvm.ComponentModel;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.ViewModels;

/// <summary>
/// Управляет состоянием предпросмотра сетки во вьюпорте Revit (кнопка «Сетка на виде»,
/// подсказка в подвале окна, видимость немодального окна и безопасное обновление сцены).
/// </summary>
public sealed partial class ViewportPreviewViewModel : ObservableObject
{
    private readonly ViewportPreviewApplicationService _previewService;

    /// <summary>true — включен предпросмотр полос рядов и порядка нумерации во вьюпорте Revit (кнопка «Сетка на виде»).</summary>
    [ObservableProperty]
    private bool _isEnabled;

    /// <summary>Текстовая подсказка в подвале о состоянии сетки (число уровней или причина упрощения).</summary>
    [ObservableProperty]
    private string _hint = string.Empty;

    /// <summary>true — в подвале нужно отображать строку состояния предпросмотра сетки.</summary>
    [ObservableProperty]
    private bool _hasInfo;

    /// <summary>true — сцена предпросмотра была автоматически упрощена из-за превышения бюджета сегментов.</summary>
    [ObservableProperty]
    private bool _isSimplified;

    /// <summary>true — главное окно открыто и не скрыто; при скрытии графика во вьюпорте очищается.</summary>
    public bool IsWindowVisible { get; private set; } = true;

    /// <summary>Пользователь включил переключатель предпросмотра — требуется немедленно пересчитать сцену.</summary>
    public event EventHandler? PreviewEnabledRequested;

    /// <summary>Создает ViewModel предпросмотра поверх сервиса приложения.</summary>
    public ViewportPreviewViewModel(ViewportPreviewApplicationService previewService)
    {
        _previewService = previewService;
    }

    /// <summary>true, если предпросмотр включен, окно видимо и открыт поддерживаемый документ.</summary>
    public bool ShouldBuildScene(bool hasValidDocument) => IsEnabled && IsWindowVisible && hasValidDocument;

    /// <summary>Строит 2D-сцену предпросмотра для переданного плана и размеров сетки (безопасно для фонового потока).</summary>
    public ViewportPreviewScene BuildScene(NumberingPlan plan, double columnWidthMm, double rowHeightMm) =>
        _previewService.BuildPreview(plan, columnWidthMm, rowHeightMm);

    /// <summary>Публикует рассчитанную сцену во вьюпорт и обновляет подсказку, либо очищает графику.</summary>
    public void PublishScene(DocumentIdentity? document, ViewportPreviewScene? scene)
    {
        if (IsEnabled && IsWindowVisible && document is not null && scene is not null)
        {
            IsSimplified = scene.IsSimplified;
            Hint = scene.IsEmpty
                ? "Сетка: нет элементов на плане"
                : scene.IsSimplified
                    ? (scene.SimplificationNote ?? "Сетка отображается в упрощённом виде")
                    : $"Сетка на виде: {scene.Layers.Count} ур.";
            HasInfo = true;
            _ = UpdateViewportPreviewSafeAsync(document, scene);
        }
        else
        {
            ResetAndClear();
        }
    }

    /// <summary>Скрывает подсказку в подвале и асинхронно очищает временную графику во вьюпорте.</summary>
    public void ResetAndClear()
    {
        ResetInfo();
        _ = ClearViewportPreviewSafeAsync();
    }

    /// <summary>Уведомляет о скрытии немодального окна и очищает временный предпросмотр во вьюпорте.</summary>
    public void OnWindowHidden()
    {
        IsWindowVisible = false;
        _ = ClearViewportPreviewSafeAsync();
    }

    /// <summary>Восстанавливает признак видимости окна при повторной активации.</summary>
    public void OnWindowShown()
    {
        IsWindowVisible = true;
    }

    /// <summary>Помечает окно скрытым и запускает очистку графики при завершении работы.</summary>
    public void DisposeClear()
    {
        IsWindowVisible = false;
        _ = ClearViewportPreviewSafeAsync();
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (value)
        {
            PreviewEnabledRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            ResetAndClear();
        }
    }

    private void ResetInfo()
    {
        Hint = string.Empty;
        HasInfo = false;
        IsSimplified = false;
    }

    private async Task UpdateViewportPreviewSafeAsync(DocumentIdentity document, ViewportPreviewScene scene)
    {
        try
        {
            await _previewService.UpdatePreviewAsync(document, scene);
        }
        catch
        {
            // Ошибки обновления вьюпорта не должны ломать UI-поток.
        }
    }

    private async Task ClearViewportPreviewSafeAsync()
    {
        try
        {
            await _previewService.ClearPreviewAsync();
        }
        catch
        {
            // Ошибки очистки вьюпорта не должны ломать UI-поток.
        }
    }
}
