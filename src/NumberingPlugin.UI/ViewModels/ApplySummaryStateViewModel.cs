using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.ViewModels;

/// <summary>
/// Состояние кнопки «Сводка» и результата последнего применения нумерации:
/// форматирует статусную строку и определяет необходимость автооткрытия окна сводки при пропусках.
/// </summary>
public sealed partial class ApplySummaryStateViewModel : ObservableObject
{
    private readonly Func<bool> _isBusyProvider;
    private ApplyResult? _lastApplyResult;

    /// <summary>true — есть результат последнего применения (включает кнопку «Сводка»).</summary>
    [ObservableProperty]
    private bool _hasLastApplySummary;

    /// <summary>true — в последнем применении были пропуски или подавленные предупреждения.</summary>
    [ObservableProperty]
    private bool _hasLastApplyWarningsOrSkips;

    /// <summary>Надпись кнопки «Сводка»; при пропусках/предупреждениях дополняется их количеством.</summary>
    [ObservableProperty]
    private string _summaryButtonText = "Сводка";

    /// <summary>Пользователь запросил сводку кнопкой — окно показывает ApplySummaryWindow.</summary>
    public event EventHandler<ApplyResult>? SummaryRequested;

    /// <summary>Создает состояние сводки с провайдером флага занятости для <c>CanExecute</c>.</summary>
    public ApplySummaryStateViewModel(Func<bool> isBusyProvider)
    {
        _isBusyProvider = isBusyProvider;
    }

    /// <summary>
    /// Фиксирует итог записи в Revit, обновляет надпись/подсветку кнопки «Сводка»
    /// и возвращает отформатированное сообщение для строки состояния.
    /// </summary>
    public string RecordResult(ApplyResult applyRes, out bool shouldAutoOpenSummary)
    {
        _lastApplyResult = applyRes;
        HasLastApplySummary = true;
        HasLastApplyWarningsOrSkips = applyRes.Skipped.Count > 0 || applyRes.SuppressedWarnings.Count > 0;

        if (applyRes.Skipped.Count > 0)
        {
            SummaryButtonText = $"Сводка (пропущ.: {applyRes.Skipped.Count})";
            shouldAutoOpenSummary = true;
            return $"Готово за {applyRes.ElapsedMs} мс: обновлено {applyRes.UpdatedCount}, пропущено {applyRes.Skipped.Count}, предупреждений: {applyRes.SuppressedWarnings.Count}.";
        }

        shouldAutoOpenSummary = false;
        if (applyRes.SuppressedWarnings.Count > 0)
        {
            SummaryButtonText = $"Сводка (предупр.: {applyRes.SuppressedWarnings.Count})";
            return $"Готово за {applyRes.ElapsedMs} мс: обновлено {applyRes.UpdatedCount} эл., подавлено предупреждений Revit: {applyRes.SuppressedWarnings.Count}.";
        }

        SummaryButtonText = "Сводка";
        return $"Готово за {applyRes.ElapsedMs} мс: обновлено {applyRes.UpdatedCount} эл., пропусков и предупреждений нет.";
    }

    /// <summary>Сбрасывает последнюю сводку (например, при закрытии или смене документа на неподдерживаемый).</summary>
    public void Reset()
    {
        _lastApplyResult = null;
        HasLastApplySummary = false;
        HasLastApplyWarningsOrSkips = false;
        SummaryButtonText = "Сводка";
        NotifyCanExecuteChanged();
    }

    /// <summary>Уведомляет WPF об изменении доступности команды «Сводка».</summary>
    public void NotifyCanExecuteChanged() => OpenSummaryCommand.NotifyCanExecuteChanged();

    private bool CanOpenSummary() => !_isBusyProvider() && _lastApplyResult is not null;

    [RelayCommand(CanExecute = nameof(CanOpenSummary))]
    private void OpenSummary()
    {
        if (_lastApplyResult is not null)
        {
            SummaryRequested?.Invoke(this, _lastApplyResult);
        }
    }
}
