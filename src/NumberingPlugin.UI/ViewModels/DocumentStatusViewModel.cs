using CommunityToolkit.Mvvm.ComponentModel;
using NumberingPlugin.Application.Models;

namespace NumberingPlugin.UI.ViewModels;

/// <summary>
/// Состояние активного документа Revit для привязки в шапке окна и предупреждении:
/// заголовок, флаг пригодности для нумерации и текст причины ограничения.
/// </summary>
public sealed partial class DocumentStatusViewModel : ObservableObject
{
    /// <summary>Идентификатор текущего документа или null, если документ не открыт.</summary>
    public DocumentIdentity? CurrentDocument { get; private set; }

    /// <summary>Заголовок активного документа или «Нет активного документа».</summary>
    [ObservableProperty]
    private string _title = "Нет активного документа";

    /// <summary>Причина неподдержки документа (.rfa, режим только для чтения).</summary>
    [ObservableProperty]
    private string _warning = string.Empty;

    /// <summary>true — показывать предупреждение о документе.</summary>
    [ObservableProperty]
    private bool _hasWarning;

    /// <summary>true — документ открыт и поддерживается; условие доступности команды «Применить».</summary>
    [ObservableProperty]
    private bool _hasValidDocument;

    /// <summary>Обновляет отображаемые свойства и возвращает true, если ключ документа изменился.</summary>
    public bool Update(DocumentStatus status)
    {
        bool documentSwitched = CurrentDocument?.Key != status.Document?.Key;
        CurrentDocument = status.Document;
        Title = status.Document?.Title ?? "Нет активного документа";
        HasValidDocument = status.HasActiveDocument && status.IsSupported;
        Warning = status.UnsupportedReason ?? string.Empty;
        HasWarning = !string.IsNullOrWhiteSpace(Warning);
        return documentSwitched;
    }

    /// <summary>Переводит состояние в «Документ закрывается...» при событии закрытия активного документа.</summary>
    public void MarkClosing()
    {
        CurrentDocument = null;
        Update(new DocumentStatus(false, false, "Документ закрывается...", null));
    }
}
