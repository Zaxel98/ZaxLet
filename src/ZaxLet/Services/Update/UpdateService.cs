using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace ZaxLet;

/// <summary>
/// Auto-update from GitHub Releases (repo in Settings.UpdateRepo). Flow: check latest release -> download ZaxLet-update.zip ->
/// verify SHA-256 -> extract to temp folder -> small script waits for ZaxLet to exit, copies files to app folder, and
/// reopens ZaxLet. User data (%LOCALAPPDATA%\ZaxLet) is untouched. Private repos cannot be accessed without a token, so
/// updates only work once the repo is public. ZAXLET_UPDATE_URL overrides the API address (testing).
/// </summary>
public static class UpdateService
{
    public static string Status = "";
    public static UpdateCheck.Release Available;
    public static bool Busy;
    public static event Action Changed;

    // Store error log in the install folder so non-admin processes cannot plant a symlink.
    static string ErrorLogPath => Path.Combine(AppContext.BaseDirectory, "update-error.log");
    static string _pendingError;

    static UpdateService()
    {
        try
        {
            if (!File.Exists(ErrorLogPath)) return;
            var msg = File.ReadAllText(ErrorLogPath).Trim();
            // The app usually cannot delete from the install folder, so remember what was already shown.
            var seenPath = Path.Combine(Settings.Dir, "update-error.seen");
            var stamp = File.GetLastWriteTimeUtc(ErrorLogPath).Ticks.ToString();
            if (msg.Length == 0 || (File.Exists(seenPath) && File.ReadAllText(seenPath) == stamp)) return;
            File.WriteAllText(seenPath, stamp);
            App.Log(new InvalidOperationException("Elevated update failed: " + msg));
            var firstLine = msg.Split('\n')[0].Trim();
            Status = L.F("Pembaruan terakhir gagal: {0}", firstLine);
            _pendingError = Status;
        }
        catch { }
    }

    static void CleanOldWorkDirs()
    {
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(Path.GetTempPath(), "zaxlet-update-*"))
                try { Directory.Delete(dir, true); } catch { }
        }
        catch { }
    }

    public static Version Current => typeof(UpdateService).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 0, 0);

    static string ApiUrl => Environment.GetEnvironmentVariable("ZAXLET_UPDATE_URL") is { Length: > 0 } u ? u
        : $"https://api.github.com/repos/{Settings.Cur.UpdateRepo}/releases/latest";

    static HttpClient Http()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("ZaxLet-updater/1.0");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    static void Set(string s) { Status = s; Changed?.Invoke(); }

    /// <summary>Check latest release. Result: <see cref="Available"/> (null if already up to date) and <see cref="Status"/>.</summary>
    public static async Task CheckAsync()
    {
        if (Busy) return;
        Busy = true; Set(L.T("Memeriksa pembaruan…"));
        try
        {
            using var http = Http();
            using var resp = await http.GetAsync(ApiUrl);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) { Available = null; Set(L.T("Belum ada rilis yang bisa diunduh (repo privat atau belum ada rilis)")); return; }
            resp.EnsureSuccessStatusCode();
            var rel = UpdateCheck.ParseRelease(await resp.Content.ReadAsStringAsync());
            Settings.Cur.UpdateCheckedAt = DateTime.Now; Settings.Save();
            if (rel == null) { Available = null; Set(L.T("Rilis terbaru tidak memuat berkas pembaruan")); return; }
            if (!UpdateCheck.IsNewer(rel.Version, Current)) { Available = null; Set(L.T("ZaxLet sudah versi terbaru")); return; }
            if (rel.Sha256.Length != 64 && rel.ShaUrl != null && UpdateCheck.HostAllowed(rel.ShaUrl))
                rel = rel with { Sha256 = UpdateCheck.ReadShaFile(await http.GetStringAsync(rel.ShaUrl)) };
            if (rel.Sha256.Length != 64) { Available = null; Set(L.T("Rilis tidak menyertakan SHA-256: pembaruan ditolak")); return; }
            if (rel.SigUrl == null || !UpdateCheck.HostAllowed(rel.SigUrl)) { Available = null; Set(L.T("Rilis tidak bertanda tangan: pembaruan ditolak")); return; }
            Available = rel;
            Set(L.F("Versi {0} tersedia", rel.Version));
        }
        catch (Exception ex) { App.Log(ex); Available = null; Set(L.T("Tidak bisa terhubung ke GitHub. Periksa internet lalu coba lagi.")); }
        finally { Busy = false; Changed?.Invoke(); }
    }

    /// <summary>Download, verify, then run copy script and exit. Fails at any stage: existing files are untouched.</summary>
    public static async Task ApplyAsync()
    {
        var rel = Available;
        if (rel == null || Busy) return;
        if (UsageHook.UpdateBlock is { } blocked) { Set(blocked); return; }
        Busy = true;
        try
        {
            CleanOldWorkDirs();
            try { if (File.Exists(ErrorLogPath)) File.Delete(ErrorLogPath); } catch { }
            if (!UpdateCheck.HostAllowed(rel.Url)) { Set(L.T("Alamat unduhan tidak diizinkan")); return; }
            var work = Path.Combine(Path.GetTempPath(), "zaxlet-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            var zip = Path.Combine(work, UpdateCheck.AssetName);
            Set(L.T("Mengunduh pembaruan…"));
            using (var http = Http())
            {
                http.Timeout = TimeSpan.FromMinutes(10);
                using var resp = await http.GetAsync(rel.Url, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                if (!UpdateCheck.HostAllowed(resp.RequestMessage?.RequestUri?.ToString() ?? rel.Url)) { Set(L.T("Alamat unduhan tidak diizinkan")); return; }
                await using var fs = File.Create(zip);
                await resp.Content.CopyToAsync(fs);
            }
            if (!UpdateCheck.Verify(zip, rel.Sha256)) { File.Delete(zip); Set(L.T("File unduhan rusak (SHA-256 tidak cocok)")); return; }
            byte[] sig;
            using (var h2 = Http())
            {
                sig = Convert.FromBase64String((await h2.GetStringAsync(rel.SigUrl)).Trim());
                if (!UpdateCheck.VerifySignature(zip, sig)) { File.Delete(zip); Set(L.T("Tanda tangan pembaruan tidak sah: dibatalkan")); return; }
            }

            var dst = AppContext.BaseDirectory.TrimEnd('\\');
            var exe = Path.Combine(dst, "ZaxLet.exe");
            bool writable;   // install folders in Program Files etc. require admin to copy: request UAC, don't fail silently after ZaxLet exits
            try { var probe = Path.Combine(dst, ".zaxlet-write-test"); File.WriteAllText(probe, ""); File.Delete(probe); writable = true; }
            catch { writable = false; }
            Set(L.T(writable ? "Memasang pembaruan…" : "Folder ZaxLet butuh izin admin untuk pembaruan: pilih Ya di jendela Windows."));
            if (writable)
            {
                var src = Path.Combine(work, "files");
                UpdateCheck.ExtractSafe(zip, src);
                var script = Path.Combine(work, "apply.cmd");
                static string Bat(string p) => p.Replace("%", "%%");
                // wait for ZaxLet to exit (max ~20 s), copy (robocopy retries while files are still locked), then reopen
                File.WriteAllText(script, "@echo off\r\n" +
                    "for /l %%i in (1,1,20) do (\r\n" +
                    "  tasklist /FI \"IMAGENAME eq ZaxLet.exe\" /NH | find /I \"ZaxLet.exe\" >nul || goto :go\r\n" +
                    "  timeout /t 1 /nobreak >nul\r\n" +
                    ")\r\n" +
                    ":go\r\n" +
                    $"robocopy \"{Bat(src)}\" \"{Bat(dst)}\" /E /R:10 /W:1 /NFL /NDL /NJH /NJS /NP >nul\r\n" +
                    "set \"rc=%errorlevel%\"\r\n" +
                    "if %rc% GEQ 8 (\r\n" +
                    $"  >\"{Bat(ErrorLogPath)}\" echo robocopy failed: %rc%\r\n" +
                    $"  start \"\" \"{Bat(exe)}\"\r\n" +
                    "  exit /b %rc%\r\n" +
                    ")\r\n" +
                    $"start \"\" \"{Bat(exe)}\" --updated\r\n");
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = work });
            }
            else
            {
                // Non-writable install: pass an inline script so nothing in %TEMP% is executed or trusted elevated; copy zip into dst and re-verify SHA-256 + signature before extracting.
                var psExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
                var cmd = BuildElevatedCommand(zip, dst, exe, Environment.ProcessId, rel.Sha256, Convert.ToBase64String(sig), ErrorLogPath);
                Process.Start(new ProcessStartInfo(psExe, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {cmd}")
                {
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = dst,
                });
            }
            Application.Current.Dispatcher.Invoke(() => Application.Current.Shutdown());
        }
        catch (Exception ex) { App.Log(ex); Set(L.T("Pembaruan gagal: ") + ex.Message); }
        finally { Busy = false; Changed?.Invoke(); }
    }

    static string BuildElevatedCommand(string zipSrc, string dst, string exe, int appPid, string expectedSha, string sigB64, string logFile)
    {
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var robocopy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "robocopy.exe");
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var ps = $@"$ErrorActionPreference = 'Stop'
$zipSrc = {Q(zipSrc)}
$dst = {Q(dst)}
$exe = {Q(exe)}
$explorer = {Q(explorer)}
$robocopy = {Q(robocopy)}
$appPid = {appPid}
$expectedSha = {Q(expectedSha)}
$sigB64 = {Q(sigB64)}
$pubB64 = {Q(UpdateCheck.PublicKeyB64)}
$logFile = {Q(logFile)}
$stage = Join-Path $dst ('.zaxlet-stage-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
try {{
  if (Test-Path -LiteralPath $logFile) {{ Remove-Item -LiteralPath $logFile -Force -ErrorAction SilentlyContinue }}
  $stageZip = Join-Path $stage 'update.zip'
  [System.IO.File]::Copy($zipSrc, $stageZip, $true)
  $fs = [System.IO.File]::OpenRead($stageZip)
  $shaAlg = [System.Security.Cryptography.SHA256]::Create()
  $ec = $null; $key = $null
  try {{
    $sha = [System.BitConverter]::ToString($shaAlg.ComputeHash($fs)).Replace('-', '').ToLowerInvariant()
    if ($sha -ne $expectedSha) {{ throw 'SHA-256 mismatch' }}
    $fs.Position = 0
    $key = [System.Security.Cryptography.CngKey]::Import([Convert]::FromBase64String($pubB64), [System.Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
    $ec = New-Object System.Security.Cryptography.ECDsaCng($key)
    $ec.HashAlgorithm = [System.Security.Cryptography.CngAlgorithm]::Sha256
    if (-not $ec.VerifyData($fs, [Convert]::FromBase64String($sigB64))) {{ throw 'Signature invalid' }}
  }} finally {{
    $fs.Dispose()
    $shaAlg.Dispose()
    if ($ec) {{ $ec.Dispose() }}
    if ($key) {{ $key.Dispose() }}
  }}
  $stageFiles = Join-Path $stage 'files'
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $za = [System.IO.Compression.ZipFile]::OpenRead($stageZip)
  try {{
    $hasExe = $false
    foreach ($e in $za.Entries) {{ if ($e.FullName -ieq 'ZaxLet.exe') {{ $hasExe = $true; break }} }}
    if (-not $hasExe) {{ throw 'Missing ZaxLet.exe' }}
    $root = [System.IO.Path]::GetFullPath($stageFiles).TrimEnd('\', '/') + '\'
    foreach ($e in $za.Entries) {{
      $t = [System.IO.Path]::GetFullPath((Join-Path $stageFiles $e.FullName))
      if (-not $t.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)) {{ throw 'Unsafe zip entry' }}
      if ($e.FullName.EndsWith('/') -or $e.FullName.EndsWith('\')) {{ [System.IO.Directory]::CreateDirectory($t) | Out-Null; continue }}
      [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($t)) | Out-Null
      [System.IO.Compression.ZipFileExtensions]::ExtractToFile($e, $t, $true)
    }}
  }} finally {{ $za.Dispose() }}
  Wait-Process -Id $appPid -Timeout 20 -ErrorAction SilentlyContinue
  & $robocopy $stageFiles $dst /E /R:10 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
  if ($LASTEXITCODE -ge 8) {{ throw ('robocopy failed: ' + $LASTEXITCODE) }}
  if (Test-Path -LiteralPath $exe) {{ & $explorer $exe }}
}} catch {{
  $msg = ('[' + (Get-Date -Format 's') + '] ' + $_.Exception.Message)
  try {{ [System.IO.File]::WriteAllText($logFile, $msg, [System.Text.Encoding]::UTF8) }} catch {{}}
  throw
}} finally {{
  Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}}";
        return Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
    }

    /// <summary>Auto-check at most once every ±20 hours; if a new version exists, the pill offers an update (click to install).</summary>
    public static async Task AutoCheckAsync()
    {
        if (_pendingError != null && IslandWindow.Instance is { } win)
        {
            var err = _pendingError;
            _pendingError = null;
            win.Alert(err, 10);
        }
        if (UsageHook.UpdateBlock != null || !Settings.Cur.AutoUpdate || (DateTime.Now - Settings.Cur.UpdateCheckedAt).TotalHours < 20) return;
        await CheckAsync();
        if (Available != null)
            IslandWindow.Instance?.Alert(L.F("ZaxLet {0} tersedia · klik untuk memperbarui", Available.Version), 20, () => _ = ApplyAsync());
    }
}
