using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>What the tool asks Windows for.</summary>
public interface IToolDialogs
{
    /// <summary>Null: cancelled.</summary>
    string? PickFile(string title, string filter);
    /// <summary>Null: cancelled.</summary>
    string? SaveFile(string title, string filter, string name);
    void ShowPreview(PreviewViewModel preview);
    void OpenFolder(string path);
    /// <summary>With everything in it, to the recycle bin of Windows.</summary>
    void RecycleFolder(string path);
    void CopyText(string text);
    /// <summary>In the browser of the user.</summary>
    void OpenPage(string url);
}

/// <param name="IsS3">The folder on this PC is only a cache: files put there by hand must be uploaded.</param>
public sealed record StoreKind(bool IsS3);
