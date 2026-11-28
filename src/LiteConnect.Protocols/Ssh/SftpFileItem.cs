namespace LiteConnect.Protocols.Ssh;

/// <summary>
/// Represents a file or directory entry returned by an SFTP directory listing.
/// </summary>
public sealed record SftpFileItem(
    string Name,
    string FullPath,
    bool IsDirectory,
    bool IsParentEntry,
    long Size,
    DateTime LastModified,
    string PermissionsText)
{
    public string Icon => IsParentEntry ? "↩" : (IsDirectory ? "📁" : "📄");

    public string SizeDisplay => IsDirectory || IsParentEntry
        ? "<DIR>"
        : FormatBytes(Size);

    public string ModifiedDisplay => IsParentEntry
        ? string.Empty
        : LastModified.ToString("yyyy-MM-dd HH:mm");

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:F1} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:F1} MB";
        double gb = mb / 1024.0;
        return $"{gb:F2} GB";
    }
}
