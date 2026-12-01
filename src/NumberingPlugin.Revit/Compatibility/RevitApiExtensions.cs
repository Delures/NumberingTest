using Autodesk.Revit.DB;

namespace NumberingPlugin.Revit.Compatibility;

internal static class RevitApiExtensions
{
    public static long GetIdValue(this ElementId elementId)
    {
#if REVIT2024_OR_GREATER
        return elementId.Value;
#else
        return elementId.IntegerValue;
#endif
    }

    public static ElementId ToElementId(this long id)
    {
#if REVIT2024_OR_GREATER
        return new ElementId(id);
#else
        return new ElementId(checked((int)id));
#endif
    }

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
