// PayloadUpdate - keeps the EMBEDDED opencode payload at the latest upstream
// (v2 npm distribution) BEFORE the folder picker, so a run never starts on a
// stale binary when the network is available.
//
// Design constraints:
// - Single-file distribution: nothing is written next to the exe. The verified
//   opencode.exe is cached in host TEMP (`opencode-portable-payload/`) and
//   reused across runs; `--clean-host` removes it.
// - Fail-open on network problems: after a short timeout the newest available
//   binary (cache, else embedded payload) is used, with a console warning.
// - Trust: future versions cannot be pre-pinned, so the gate is TLS + the
//   SHA-512 `dist.integrity` published by npm for that exact version, plus a
//   real `--version` smoke test before the binary is adopted.
// - Same-major only: a 3.x CLI may change flags the launcher relies on, so it
//   is ignored until a launcher release ships it.
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

internal static class PayloadUpdate
{
    internal const string DisableEnv = "OPENCODE_PORTABLE_PAYLOAD_UPDATE";
    internal const string CacheDirName = "opencode-portable-payload";

    private const string VersionApi = "https://opencode.ai/update/api/latest/cli/npm";
    private const string NpmMeta = "https://registry.npmjs.org/@opencode/cli-windows-x64/{0}";
    private const string NpmTarballPrefix = "https://registry.npmjs.org/@opencode/cli-windows-x64/-/";
    private const int SupportedMajor = 2;
    private const long MinExeBytes = 10L * 1024 * 1024;
    private const long MaxExeBytes = 400L * 1024 * 1024;
    private const long MaxTgzBytes = 500L * 1024 * 1024;
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan OfflineBackoff = TimeSpan.FromHours(1);

    internal static string CacheDir => Path.Combine(Path.GetTempPath(), CacheDirName);

    /// <summary>
    /// Returns the best usable opencode.exe (cache) or null to let the caller
    /// extract the embedded payload. Never throws: any failure degrades to the
    /// newest binary already available.
    /// </summary>
    internal static string? EnsureLatest()
    {
        string embedded = EmbeddedVersion();
        if (embedded.Length == 0)
        {
            // Dev build without an embedded payload: nothing to compare against,
            // keep the historical no-network behavior.
            return null;
        }

        string? cached = BestCached(out string cachedVer);
        // A cache older than the embedded payload (newer launcher build) must
        // never win: fall back to the embedded binary.
        if (cached is not null && CompareSemver(embedded, cachedVer) > 0)
        {
            cached = null;
            cachedVer = "";
        }
        if (Environment.GetEnvironmentVariable(DisableEnv) == "0")
        {
            if (cached is not null)
                Console.WriteLine($"[payload] opencode {cachedVer} (cache; aggiornamenti disattivati)");
            return cached;
        }

        try
        {
            string dir = CacheDir;
            Directory.CreateDirectory(dir);
            string failMarker = Path.Combine(dir, "last-fail");
            if (File.Exists(failMarker) &&
                DateTime.UtcNow - File.GetLastWriteTimeUtc(failMarker) < OfflineBackoff)
            {
                // Recent network failure: do not make every launch wait again.
                if (cached is not null) Console.WriteLine($"[payload] opencode {cachedVer} (cache)");
                return cached;
            }

            string current = Newer(embedded, cachedVer);
            string? latest = LatestVersion();
            if (latest is null)
            {
                TryTouch(failMarker);
                WarnFallback(current);
                return cached;
            }
            try { if (File.Exists(failMarker)) File.Delete(failMarker); } catch { }

            if (!IsSemver(latest) || Major(latest) != SupportedMajor)
            {
                if (cached is not null) Console.WriteLine($"[payload] opencode {cachedVer} (cache)");
                return cached;
            }
            if (CompareSemver(latest, current) <= 0)
            {
                if (cached is not null) Console.WriteLine($"[payload] opencode {cachedVer} (cache)");
                return cached;
            }

            Console.WriteLine($"[payload] opencode {latest} disponibile (in uso {current}): aggiorno prima del selettore cartella...");
            string? fresh = DownloadAndVerify(latest);
            if (fresh is null)
            {
                TryTouch(failMarker);
                WarnFallback(current);
                return cached;
            }
            Console.WriteLine($"[payload] opencode {latest} pronto.");
            Prune(latest);
            return fresh;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[payload] aggiornamento non riuscito (" + ex.GetType().Name + "); uso la versione disponibile.");
            return cached;
        }
    }

    private static void WarnFallback(string current)
    {
        Console.Error.WriteLine($"[payload] controllo aggiornamenti non disponibile; uso opencode {current}.");
    }

    // ---- version plumbing -------------------------------------------------

    private static string EmbeddedVersion()
    {
        try
        {
            using Stream? s = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("OpencodePortable.payload.opencode.version");
            if (s is null) return "";
            using var sr = new StreamReader(s);
            string v = (sr.ReadToEnd() ?? "").Trim().TrimStart('v');
            return IsSemver(v) ? v : "";
        }
        catch { return ""; }
    }

    private static string? LatestVersion()
    {
        string? v = LatestFrom(VersionApi, "version");
        if (v is not null) return v;
        // Fallback: the npm "latest" document is authoritative for the tarball
        // we actually download, in case the update endpoint is unreachable.
        return LatestFrom("https://registry.npmjs.org/@opencode/cli-windows-x64/latest", "version");
    }

    private static string? LatestFrom(string url, string property)
    {
        try
        {
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            using var cts = new CancellationTokenSource(MetadataTimeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.ParseAdd("application/json");
            req.Headers.UserAgent.ParseAdd("opencode-portable");
            using var resp = http.SendAsync(req, cts.Token).GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode) return null;
            string body = resp.Content.ReadAsStringAsync(cts.Token).GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty(property, out JsonElement v)) return null;
            string s = (v.GetString() ?? "").Trim().TrimStart('v');
            return IsSemver(s) ? s : null;
        }
        catch { return null; }
    }

    internal static bool IsSemver(string? v)
    {
        if (string.IsNullOrEmpty(v)) return false;
        string[] p = v.Split('.');
        if (p.Length != 3) return false;
        foreach (string part in p)
        {
            if (part.Length == 0 || part.Length > 9) return false;
            foreach (char c in part) if (c < '0' || c > '9') return false;
        }
        return true;
    }

    private static int Major(string v) => int.Parse(v.Split('.')[0]);

    internal static int CompareSemver(string a, string b)
    {
        int[] pa = a.Split('.').Select(int.Parse).ToArray();
        int[] pb = b.Split('.').Select(int.Parse).ToArray();
        for (int i = 0; i < 3; i++)
        {
            int c = pa[i].CompareTo(pb[i]);
            if (c != 0) return c;
        }
        return 0;
    }

    private static string Newer(string a, string b)
        => IsSemver(b) && CompareSemver(b, a) > 0 ? b : a;

    // ---- cache ------------------------------------------------------------

    private static string? BestCached(out string version)
    {
        version = "";
        try
        {
            string dir = CacheDir;
            if (!Directory.Exists(dir)) return null;
            var candidates = new List<(string Ver, string File)>();
            foreach (string file in Directory.GetFiles(dir, "opencode-*.exe"))
            {
                string name = Path.GetFileName(file);
                string v = name["opencode-".Length..^".exe".Length];
                if (!IsSemver(v) || Major(v) != SupportedMajor) continue;
                candidates.Add((v, file));
            }
            // Highest version first: hash only until one passes (one 260 MB
            // read, not one per cached copy).
            candidates.Sort((a, b) => CompareSemver(b.Ver, a.Ver));
            foreach (var (v, file) in candidates)
            {
                if (!CachedHashOk(file)) continue;
                version = v;
                return file;
            }
        }
        catch { }
        return null;
    }

    private static bool CachedHashOk(string file)
    {
        try
        {
            string sidecar = file + ".sha256";
            if (!File.Exists(sidecar)) return false;
            var fi = new FileInfo(file);
            if (fi.Length < MinExeBytes || fi.Length > MaxExeBytes) return false;
            string expected = File.ReadAllText(sidecar).Trim().ToLowerInvariant();
            if (expected.Length != 64) return false;
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(file);
            string actual = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
            return actual == expected;
        }
        catch { return false; }
    }

    // ---- download + verify ------------------------------------------------

    private static string? DownloadAndVerify(string version)
    {
        string dir = CacheDir;
        Directory.CreateDirectory(dir);
        string final = Path.Combine(dir, $"opencode-{version}.exe");
        if (File.Exists(final) && CachedHashOk(final)) return final;

        // A leftover .part is an interrupted copy: never adopted.
        foreach (string p in Directory.GetFiles(dir, "*.part"))
            try { File.Delete(p); } catch { }

        string tgz = Path.Combine(dir, $"cli-{version}.tgz.part");
        string exePart = final + ".part";
        try
        {
            (string integrity, string url) = NpmArtifact(version);
            if (!url.StartsWith(NpmTarballPrefix, StringComparison.Ordinal))
                throw new InvalidOperationException("tarball URL inatteso");

            Console.WriteLine($"[payload] scarico opencode {version} ({url})...");
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using (var resp = http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).GetAwaiter().GetResult())
            {
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"HTTP {(int)resp.StatusCode}");
                long total = resp.Content.Headers.ContentLength ?? 0;
                if (total > MaxTgzBytes) throw new InvalidOperationException("archivio troppo grande");
                // Streams must be closed BEFORE VerifyTgz reads the file back.
                using (var src = resp.Content.ReadAsStream())
                using (var dst = File.Create(tgz))
                {
                    byte[] buf = new byte[81920];
                    long done = 0;
                    int lastPct = -10;
                    int n;
                    while (true)
                    {
                        // Idle timeout: a stalled connection must not hang the
                        // launcher before the picker forever.
                        n = src.ReadAsync(buf.AsMemory(0, buf.Length))
                            .AsTask().WaitAsync(TimeSpan.FromSeconds(90))
                            .GetAwaiter().GetResult();
                        if (n <= 0) break;
                        dst.Write(buf, 0, n);
                        done += n;
                        if (total > 0)
                        {
                            int pct = (int)(done * 100 / total);
                            if (pct >= lastPct + 10)
                            {
                                lastPct = pct;
                                Console.WriteLine($"[payload] download {pct}% ({done / (1024 * 1024)}/{total / (1024 * 1024)} MB)");
                            }
                        }
                    }
                }
            }
            VerifyTgz(tgz, integrity);
            ExtractExe(tgz, exePart);
            if (!SmokeTest(exePart, version))
                throw new InvalidOperationException("il binario scaricato non si avvia o riporta un'altra versione");

            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(exePart))
                File.WriteAllText(final + ".sha256",
                    Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant());
            File.Move(exePart, final, overwrite: true);
            return final;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[payload] download/verifica fallito: {ex.Message}");
            return null;
        }
        finally
        {
            try { if (File.Exists(tgz)) File.Delete(tgz); } catch { }
            try { if (File.Exists(exePart)) File.Delete(exePart); } catch { }
        }
    }

    private static (string integrity, string url) NpmArtifact(string version)
    {
        string metaUrl = string.Format(NpmMeta, version);
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var cts = new CancellationTokenSource(MetadataTimeout);
        using var req = new HttpRequestMessage(HttpMethod.Get, metaUrl);
        req.Headers.Accept.ParseAdd("application/json");
        using var resp = http.SendAsync(req, cts.Token).GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"npm HTTP {(int)resp.StatusCode}");
        string body = resp.Content.ReadAsStringAsync(cts.Token).GetAwaiter().GetResult();
        using var doc = JsonDocument.Parse(body);
        JsonElement dist = doc.RootElement.GetProperty("dist");
        string integrity = (dist.GetProperty("integrity").GetString() ?? "").Trim();
        string url = (dist.GetProperty("tarball").GetString() ?? "").Trim();
        if (!integrity.StartsWith("sha512-", StringComparison.Ordinal) || url.Length == 0)
            throw new InvalidOperationException("metadata npm senza integrity sha512");
        return (integrity, url);
    }

    private static void VerifyTgz(string file, string integrity)
    {
        using var sha = SHA512.Create();
        using var fs = File.OpenRead(file);
        string actual = "sha512-" + Convert.ToBase64String(sha.ComputeHash(fs));
        if (!string.Equals(actual, integrity, StringComparison.Ordinal))
            throw new InvalidOperationException("hash sha512 non corrisponde all'integrity npm");
    }

    private static void ExtractExe(string tgz, string dest)
    {
        using var gz = new GZipStream(File.OpenRead(tgz), CompressionMode.Decompress);
        using var tar = new TarReader(gz);
        TarEntry? entry;
        while ((entry = tar.GetNextEntry()) is not null)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                continue;
            if (!entry.Name.Replace('\\', '/').EndsWith("opencode.exe", StringComparison.OrdinalIgnoreCase))
                continue;
            if (entry.DataStream is null) throw new InvalidOperationException("entry senza dati");
            using var dst = File.Create(dest);
            entry.DataStream.CopyTo(dst);
            if (dst.Length < MinExeBytes || dst.Length > MaxExeBytes)
                throw new InvalidOperationException("dimensione exe sospetta");
            return;
        }
        throw new InvalidOperationException("opencode.exe assente nel tgz");
    }

    private static bool SmokeTest(string exe, string expectedVersion)
    {
        try
        {
            string verifyHome = Path.Combine(CacheDir, "verify");
            Directory.CreateDirectory(verifyHome);
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--version");
            foreach (string v in new[] { "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME", "XDG_STATE_HOME" })
                psi.Environment[v] = verifyHome;
            psi.Environment["TMP"] = verifyHome;
            psi.Environment["TEMP"] = verifyHome;
            using var p = Process.Start(psi);
            if (p is null) return false;
            string outp = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            if (!p.WaitForExit(30000)) { try { p.Kill(true); } catch { } return false; }
            bool ok = p.ExitCode == 0 && outp.Contains(expectedVersion, StringComparison.Ordinal);
            try { Directory.Delete(verifyHome, recursive: true); } catch { }
            return ok;
        }
        catch { return false; }
    }

    // ---- housekeeping -----------------------------------------------------

    private static void Prune(string keepVersion)
    {
        try
        {
            var versions = new List<(string Ver, string File)>();
            foreach (string file in Directory.GetFiles(CacheDir, "opencode-*.exe"))
            {
                string v = Path.GetFileName(file)["opencode-".Length..^".exe".Length];
                if (IsSemver(v)) versions.Add((v, file));
            }
            versions.Sort((a, b) => CompareSemver(b.Ver, a.Ver));
            // Keep the new one plus the previous; drop the rest.
            for (int i = 2; i < versions.Count; i++)
            {
                try { File.Delete(versions[i].File); } catch { }
                try { File.Delete(versions[i].File + ".sha256"); } catch { }
            }
        }
        catch { }
    }

    private static void TryTouch(string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, DateTime.UtcNow.ToString("O"));
        }
        catch { }
    }

    /// <summary>Manual download/verify test (--test-payload-fetch x.y.z).</summary>
    internal static int TestFetch(string version)
    {
        if (!IsSemver(version))
        {
            Console.Error.WriteLine("[test-payload-fetch] versione non valida (x.y.z)");
            return 1;
        }
        string? path = DownloadAndVerify(version);
        if (path is null)
        {
            Console.Error.WriteLine("[test-payload-fetch] FAIL");
            return 1;
        }
        Console.WriteLine($"[test-payload-fetch] OK -> {path}");
        return 0;
    }

    /// <summary>Version-compare regression vectors (--test-payload-compare).</summary>
    internal static int TestCompare()
    {
        (string A, string B, int Want)[] vec =
        {
            ("2.4.3", "2.4.5", -1),
            ("2.4.5", "2.4.5", 0),
            ("2.4.5", "2.4.3", 1),
            ("2.10.0", "2.9.9", 1),
            ("2.9.9", "2.10.0", -1),
            ("2.0.0", "2.0.0", 0),
        };
        foreach (var (a, b, want) in vec)
        {
            int got = CompareSemver(a, b);
            bool ok = Math.Sign(got) == want;
            Console.WriteLine($"[test-payload-compare] {a} vs {b}: {got} (atteso {want}){(ok ? "" : " FAIL")}");
            if (!ok) return 1;
        }
        foreach (string bad in new[] { "", "2.4", "2.4.5-beta", "v2.4.5", "bogus", "2..5", "2.4.5.6" })
        {
            bool ok = !IsSemver(bad);
            Console.WriteLine($"[test-payload-compare] semver '{bad}': {!ok} (atteso False){(ok ? "" : " FAIL")}");
            if (!ok) return 1;
        }
        Console.WriteLine("[test-payload-compare] OK");
        return 0;
    }
}
