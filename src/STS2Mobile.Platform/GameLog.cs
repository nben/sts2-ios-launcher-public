using System.Globalization;
using System.Text;

namespace STS2Mobile.Platform;

/// <summary>
/// Preserves the last actual game launch's log separately from launcher-only opens and prepares a dated
/// <c>.txt</c> copy (including <c>watch.log</c> when present) for iOS's share sheet.
/// </summary>
public static class GameLog
{
    public const string LastLaunchFile = "full-game-previous.log";
    public const string LastGameLaunchFile = "full-game-last-game.log";
    public const string GameLaunchMarkerFile = "game-launch-active";
    public const string WatchLogFile = "watch.log";

    /// <summary>
    /// Marks the current launch as an actual game launch so the next startup's log rotation in
    /// <c>native/gpu_watch.mm</c> copies its log to <see cref="LastGameLaunchFile"/> instead of
    /// letting launcher-only opens overwrite it.
    /// </summary>
    public static void MarkGameLaunchStarted(string documents)
    {
        Directory.CreateDirectory(documents);
        File.WriteAllText(Path.Combine(documents, GameLaunchMarkerFile), "");
    }

    /// <summary>Whether there is a preserved game log, previous launch log, or non-empty <c>watch.log</c> to share.</summary>
    public static bool HasLastLaunch(string documents) =>
        ResolvePrimaryLog(documents) != null || HasWatchLog(documents);

    /// <summary>
    /// Builds a dated <c>.txt</c> copy in <paramref name="folder"/> (replacing any earlier copy there) from the
    /// last actual game launch's log (falling back to the previous launch's log) plus <c>watch.log</c> when present.
    /// Returns null when no shareable log exists.
    /// </summary>
    public static string? CopyForSharing(string documents, string folder)
    {
        string? primary = ResolvePrimaryLog(documents);
        string watch = Path.Combine(documents, WatchLogFile);
        bool includeWatch = HasWatchLog(documents);
        if (primary == null && !includeWatch) return null;

        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);

        DateTime stampSource = File.GetLastWriteTime(primary ?? watch);
        string copy = Path.Combine(folder, $"game-log-{stampSource.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture)}.txt");

        if (primary != null && !includeWatch)
        {
            File.Copy(primary, copy);
            return copy;
        }

        using var output = new FileStream(copy, FileMode.Create, FileAccess.Write, FileShare.None);
        if (primary != null)
        {
            int lastByte = AppendFile(primary, output);
            string separator = lastByte == '\n' ? "\n--- watch.log ---\n" : "\n\n--- watch.log ---\n";
            byte[] header = Encoding.UTF8.GetBytes(separator);
            output.Write(header, 0, header.Length);
        }
        else
        {
            byte[] header = Encoding.UTF8.GetBytes("--- watch.log ---\n");
            output.Write(header, 0, header.Length);
        }
        AppendFile(watch, output);
        return copy;
    }

    private static string? ResolvePrimaryLog(string documents)
    {
        string lastGame = Path.Combine(documents, LastGameLaunchFile);
        if (File.Exists(lastGame)) return lastGame;
        string previous = Path.Combine(documents, LastLaunchFile);
        if (File.Exists(previous)) return previous;
        return null;
    }

    private static bool HasWatchLog(string documents)
    {
        string watch = Path.Combine(documents, WatchLogFile);
        return File.Exists(watch) && new FileInfo(watch).Length > 0;
    }

    private static int AppendFile(string path, Stream output)
    {
        int lastByte = -1;
        byte[] buffer = new byte[16 * 1024];
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        while (true)
        {
            int read = input.Read(buffer, 0, buffer.Length);
            if (read == 0) break;
            output.Write(buffer, 0, read);
            lastByte = buffer[read - 1];
        }
        return lastByte;
    }
}
