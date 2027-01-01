namespace Lunar.Windows.Downloads;

/// <summary>Files that another program is writing, opened so that it can go on, rename and delete them.</summary>
internal static class LocalFile
{
    /// <summary>Only a file on a drive of this PC, never a path that makes Windows ask another computer.</summary>
    public static bool IsOnADrive(string path) => path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' && !path.Contains('\0', StringComparison.Ordinal);

    public static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);

    /// <summary>The true length, which the folder does not know while the file is written; -1 when it is not there.</summary>
    public static long Length(string path)
    {
        try
        {
            using var file = Open(path);
            return file.Length;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return -1;
        }
    }

    public static bool IsExpected(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or global::System.Security.SecurityException;
}
