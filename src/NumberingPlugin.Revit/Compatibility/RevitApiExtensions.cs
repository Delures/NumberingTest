using Autodesk.Revit.DB;

namespace NumberingPlugin.Revit.Compatibility;

/// <summary>
/// Слой совместимости Revit 2021–2025: скрывает различия API за условной компиляцией
/// (сборка каждой версии идет со своим define REVIT20XX_OR_GREATER из Directory.Build.props),
/// чтобы остальной код адаптера писался против единого API.
/// </summary>
internal static class RevitApiExtensions
{
    /// <summary>Числовое значение ElementId: Value (long) в Revit 2024+, IntegerValue (int) в более ранних.</summary>
    public static long GetIdValue(this ElementId elementId)
    {
#if REVIT2024_OR_GREATER
        return elementId.Value;
#else
        return elementId.IntegerValue;
#endif
    }

    /// <summary>Обратное преобразование: числовой Id → ElementId; для старых версий — checked-сужение к int.</summary>
    public static ElementId ToElementId(this long id)
    {
#if REVIT2024_OR_GREATER
        return new ElementId(id);
#else
        return new ElementId(checked((int)id));
#endif
    }

    /// <summary>
    /// Уникальный ключ документа для сравнения «тот ли это документ»:
    /// CreationGUID в Revit 2024+, в более ранних — композит из UniqueId проекта, пути и заголовка.
    /// </summary>
    public static string GetDocumentKey(this Document doc)
    {
#if REVIT2024_OR_GREATER
        return doc.CreationGUID.ToString("N");
#else
        string projectUid = doc.ProjectInformation?.UniqueId ?? string.Empty;
        return $"{projectUid}|{doc.PathName}|{doc.Title}";
#endif
    }
}
