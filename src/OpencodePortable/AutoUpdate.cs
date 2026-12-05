// Background auto-update for the portable exe (hybrid model).
// Design constraints (see README trust model):
// - Once a day at most: the check is throttled by a small cache file in host
//   TEMP (no config file, no state next to the exe). Cache holds only the
//   last check time, the release tag and its public asset URLs.
// - Background: the check/download runs while opencode is open, so startup
//   stays fast and a slow/absent network never blocks the run. Failures are
//   silent and retried on a later launch.
// - Same trust gate as --update: release .sha256 from the SAME release,
//   fail-closed, size floor (Updater.DownloadAndVerify).
// - Staged as soon as it is verified (`.new.exe` next to the exe), so an
//   abrupt close (window X: no managed finally) still leaves the verified
//   update for the next launch; the existing detached mover applies it.
// - Opt-out: OPENCODE_PORTABLE_AUTO_UPDATE=0 (also false/off/no).
// SPDX-License-Identifier: MIT
using System.Text.Json;

namespace OpencodePortable;

internal static class AutoUpdate
{
    private const string DisableEnv = "OPENCODE_PORTABLE_AUTO_UPDATE";
    internal const string CacheFileName = "opencode-portable-update-check.json";
    internal const string CacheFileNamePattern = "opencode-portable-update-check*";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    // Small trust margin: a couple of seconds for a check that may already be
    // finishing at close. A download that is still running is cancelled and
    // its temp dir removed (the cache makes the next launch retry it).
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(2);

    private sealed record CacheEntry(string CheckedUtc, string Tag, string ExeUrl, string HashUrl);

    /// <summary>One background check/download. Disposed on exit in all paths.</summary>
    internal sealed class Session
    {
        private readonly CancellationTokenSource _cts = new();
        internal string TempDir { get; }
        internal Task<bool> Staged { get; }
        internal string? LatestTag { get; set; }

        internal Session(string tempDir)
        {
            TempDir = tempDir;
            Staged = Task.Run(() => RunAsync(this, tempDir, _cts.Token));
        }

        internal void Cancel()
        {
            try { _cts.Cancel(); } catch { }
        }
    }

    internal static bool Disabled()
    {
        string v = (Environment.GetEnvironmentVariable(DisableEnv) ?? "").Trim().ToLowerInvariant();
        return v is "0" or "false" or "off" or "no";
    }

    /// <summary>
    /// Starts the background check. Returns null when disabled; every failure
    /// inside is best-effort and never affects the run.
    /// </summary>
    internal static Session? Begin()
    {
        if (Disabled()) return null;
        // The temp dir is created lazily in RunAsync, only when there is
        // something to download: a common no-update run writes nothing.
        string tmpDir = Path.Combine(Path.GetTempPath(),
            "opencode-portable-update-" + Guid.NewGuid().ToString("N"));
        return new Session(tmpDir);
    }

    private static async Task<bool> RunAsync(Session session, string tmpDir, CancellationToken ct)
    {
        try
        {
            // A verified `.new.exe` left by a previous run (abrupt close before
            // the swap) is already the update: do not download it again.
            string? exeDir = ExeDir();
            if (exeDir is not null && Updater.StaleNewExe(exeDir) is not null)
                return true;

            string current = Updater.CurrentVersion();
            string cachePath = CachePath();
            Updater.ReleaseInfo? rel = null;
            var cached = ReadCache(cachePath);
            var checkedAt = cached is null ? null : ParseUtc(cached.CheckedUtc);
            if (cached is not null && checkedAt is not null
                && DateTimeOffset.UtcNow - checkedAt.Value < CheckInterval)
            {
                rel = new Updater.ReleaseInfo(cached.Tag, cached.ExeUrl, cached.HashUrl);
            }
            if (rel is null)
            {
                rel = await Updater.FetchLatestAsync(ct).ConfigureAwait(false);
                if (rel is null) return false; // offline / rate-limited: try again later
                WriteCache(cachePath, new CacheEntry(
                    DateTimeOffset.UtcNow.ToString("O"), rel.Tag, rel.ExeUrl, rel.HashUrl));
            }
            if (!Updater.IsNewer(current, rel.Tag.TrimStart('v', 'V'))) return false;
            session.LatestTag = rel.Tag;
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(tmpDir);
            string? tmpExe = Updater.DownloadAndVerify(rel, tmpDir, _ => { }, _ => { }, ct);
            if (tmpExe is null) return false;
            return StageNextToExe(tmpExe);
        }
        catch { return false; }
    }

    /// <summary>
    /// Stages the verified exe next to the running one. Copy goes to `.part`
    /// first: an interrupted copy must never leave a truncated `.new.exe` that
    /// the next launch would happily apply.
    /// </summary>
    private static bool StageNextToExe(string tmpExe)
    {
        string? part = null;
        try
        {
            string? dir = ExeDir();
            if (dir is null) return false;
            string staged = Path.Combine(dir, Updater.StagedNewExeName);
            part = staged + ".part";
            File.Copy(tmpExe, part, overwrite: true);
            File.Move(part, staged, overwrite: true);
            return true;
        }
        catch
        {
            try { if (part is not null && File.Exists(part)) File.Delete(part); } catch { }
            return false;
        }
    }

    /// <summary>
    /// Called after opencode exits: spawns the existing detached replace
    /// helper when the download already staged `.new.exe`. Silent when there is
    /// nothing to apply; removes the temp dir in every path.
    /// </summary>
    /// <returns>True when this call spawned the replace helper.</returns>
    internal static bool Finish(Session? session)
    {
        if (session is null) return false;
        bool staged = false;
        bool spawned = false;
        try
        {
            if (session.Staged.Wait(ExitWait)) staged = session.Staged.Result;
        }
        catch { }
        if (staged)
        {
            try
            {
                string? self = Environment.ProcessPath;
                string? dir = ExeDir();
                if (!string.IsNullOrEmpty(self) && dir is not null)
                    spawned = Updater.StageReplacePaths(Path.Combine(dir, Updater.StagedNewExeName), self);
            }
            catch { }
            try
            {
                if (spawned)
                    Console.WriteLine(session.LatestTag is null
                        ? "[update] aggiornamento già in staging: verrà applicato alla chiusura."
                        : $"[update] aggiornamento {session.LatestTag} scaricato e verificato: verrà applicato alla chiusura.");
                else
                    // `.new.exe` stays: next launch reports it and retries on exit.
                    Console.Error.WriteLine("[update] aggiornamento pronto ma replace automatico non avviato: riproverò al prossimo avvio.");
            }
            catch { }
        }
        else
        {
            session.Cancel();
            try { session.Staged.Wait(ExitWait); } catch { }
        }
        try { PortableRun.RobustDelete(session.TempDir, 3000); } catch { }
        return staged && spawned;
    }

    private static string? ExeDir()
    {
        try
        {
            string? self = Environment.ProcessPath;
            if (string.IsNullOrEmpty(self)) return null;
            string dir = Path.GetDirectoryName(Path.GetFullPath(self)) ?? "";
            return dir.Length > 0 ? dir : null;
        }
        catch { return null; }
    }

    private static string CachePath() => Path.Combine(Path.GetTempPath(), CacheFileName);

    private static CacheEntry? ReadCache(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var e = JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(path));
            if (e is null || string.IsNullOrWhiteSpace(e.Tag)
                || string.IsNullOrWhiteSpace(e.ExeUrl) || string.IsNullOrWhiteSpace(e.HashUrl))
                return null;
            return e;
        }
        catch { return null; }
    }

    private static void WriteCache(string path, CacheEntry entry)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(entry)); }
        catch { }
    }

    private static DateTimeOffset? ParseUtc(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return DateTimeOffset.TryParse(s, null,
            System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at : null;
    }
}
