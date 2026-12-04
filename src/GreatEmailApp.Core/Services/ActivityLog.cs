// FILE: src/GreatEmailApp.Core/Services/ActivityLog.cs
// Created: 2026-12-04 | Revised: 2026-12-04 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Plain-text timeline of background mail work: each poll (how long, what was
// new) and each rule action (when, what, how long). Lets us see where time
// goes when mail seems slow to land in its folder — e.g. the 2026-12-04 test
// mail that reached the server in 4 s but showed up in its rule folder ~8 min
// later. Local-only, never synced.
//
// %LOCALAPPDATA%\GreatEmailApp\logs\activity.log, rolled to activity.1.log at
// 1 MB (so at most ~2 MB on disk). Writing never throws.

using GreatEmailApp.Core.Storage;

namespace GreatEmailApp.Core.Services;

public static class ActivityLog
{
    public const long MaxBytes = 1_000_000;
    private static readonly object Gate = new();

    /// <summary>Folder the log lives in. Tests point this at a temp folder.</summary>
    internal static string Folder { get; set; } = AppPaths.LogsFolder;

    public static string CurrentPath => Path.Combine(Folder, "activity.log");
    public static string PreviousPath => Path.Combine(Folder, "activity.1.log");

    /// <param name="kind">Short tag: POLL, RULE, SWEEP.</param>
    public static void Write(string kind, string text)
    {
        try
        {
            var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} {kind,-5} {text.ReplaceLineEndings(" ")}{Environment.NewLine}";
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var path = CurrentPath;
                var info = new FileInfo(path);
                if (info.Exists && info.Length >= MaxBytes)
                    File.Move(path, PreviousPath, overwrite: true);
                File.AppendAllText(path, line);
            }
        }
        catch
        {
            // A log must never break mail processing.
        }
    }
}
