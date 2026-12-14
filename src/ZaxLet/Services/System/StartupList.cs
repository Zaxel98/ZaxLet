using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace ZaxLet;

public sealed record StartupEntry(string Name, string Command, string Source, bool Enabled, bool NeedsAdmin, string ValueName, string Publisher = "");

/// <summary>Enumerates Windows startup items (Run keys and Startup folders) and toggles their StartupApproved state.</summary>
public static class StartupList
{
    static readonly ConcurrentDictionary<string, string> PublisherCache = new(StringComparer.OrdinalIgnoreCase);
    const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovedRun = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string ApprovedRun32 = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    const string ApprovedFolder = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    public static bool IsEnabledBlob(byte[] blob)
    {
        if (blob == null || blob.Length == 0) return true;
        return (blob[0] & 1) == 0;
    }

    public static List<StartupEntry> List()
    {
        var items = new List<StartupEntry>();

        ReadRunKey(items, RegistryHive.CurrentUser, RegistryView.Registry64, RunSubKey, ApprovedRun, "HKCU Run", false);
        ReadRunKey(items, RegistryHive.LocalMachine, RegistryView.Registry64, RunSubKey, ApprovedRun, "HKLM Run", true);
        ReadRunKey(items, RegistryHive.LocalMachine, RegistryView.Registry32, RunSubKey, ApprovedRun32, "HKLM Run (32-bit)", true);

        ReadStartupFolder(
            items,
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            RegistryHive.CurrentUser,
            ApprovedFolder,
            "Folder Startup (user)",
            false);

        ReadStartupFolder(
            items,
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            RegistryHive.LocalMachine,
            ApprovedFolder,
            "Folder Startup (semua)",
            true);

        return items;
    }

    public static (bool Ok, string Msg) SetEnabled(StartupEntry e, bool enabled)
    {
        if (e == null || string.IsNullOrWhiteSpace(e.ValueName))
            return (false, "Entri startup tidak valid.");

        if (!TryResolveApprovedLocation(e.Source, out var hive, out var approvedSubKey, out var needsAdmin))
            return (false, "Sumber startup tidak dikenali.");

        byte[] blob = BuildApprovedBlob(enabled);

        if (!needsAdmin && hive == RegistryHive.CurrentUser)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
                using var key = baseKey.CreateSubKey(approvedSubKey, true);
                if (key == null) return (false, "Gagal membuka kunci registri startup.");
                key.SetValue(e.ValueName, blob, RegistryValueKind.Binary);
                return (true, enabled ? "Startup diaktifkan." : "Startup dinonaktifkan.");
            }
            catch
            {
                return (false, "Gagal mengubah status startup.");
            }
        }

        // HKLM writes require elevated reg.exe
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = System.IO.Path.Combine(Environment.SystemDirectory, "reg.exe"),
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            psi.ArgumentList.Add("add");
            psi.ArgumentList.Add($@"HKLM\{approvedSubKey}");
            psi.ArgumentList.Add("/v");
            psi.ArgumentList.Add(e.ValueName);
            psi.ArgumentList.Add("/t");
            psi.ArgumentList.Add("REG_BINARY");
            psi.ArgumentList.Add("/d");
            psi.ArgumentList.Add(Convert.ToHexString(blob));
            psi.ArgumentList.Add("/f");
            psi.ArgumentList.Add("/reg:64");

            using var proc = Process.Start(psi);
            if (proc == null) return (false, "Gagal menjalankan reg.exe.");
            if (!proc.WaitForExit(15000)) return (false, "Proses reg.exe kehabisan waktu.");
            return proc.ExitCode == 0
                ? (true, enabled ? "Startup diaktifkan." : "Startup dinonaktifkan.")
                : (false, "Gagal mengubah status startup.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, "Izin administrator dibatalkan.");
        }
        catch
        {
            return (false, "Gagal mengubah status startup.");
        }
    }

    static byte[] BuildApprovedBlob(bool enabled)
    {
        var blob = new byte[12];
        if (enabled)
        {
            blob[0] = 0x02;
        }
        else
        {
            blob[0] = 0x03;
            long ft = DateTime.UtcNow.ToFileTimeUtc();
            BitConverter.TryWriteBytes(blob.AsSpan(4, 8), ft);
        }
        return blob;
    }

    static bool TryResolveApprovedLocation(string source, out RegistryHive hive, out string subKey, out bool needsAdmin)
    {
        switch (source)
        {
            case "HKCU Run":
                hive = RegistryHive.CurrentUser;
                subKey = ApprovedRun;
                needsAdmin = false;
                return true;
            case "HKLM Run":
                hive = RegistryHive.LocalMachine;
                subKey = ApprovedRun;
                needsAdmin = true;
                return true;
            case "HKLM Run (32-bit)":
                hive = RegistryHive.LocalMachine;
                subKey = ApprovedRun32;
                needsAdmin = true;
                return true;
            case "Folder Startup (user)":
                hive = RegistryHive.CurrentUser;
                subKey = ApprovedFolder;
                needsAdmin = false;
                return true;
            case "Folder Startup (semua)":
                hive = RegistryHive.LocalMachine;
                subKey = ApprovedFolder;
                needsAdmin = true;
                return true;
            default:
                hive = RegistryHive.CurrentUser;
                subKey = null;
                needsAdmin = false;
                return false;
        }
    }

    static void ReadRunKey(
        List<StartupEntry> items,
        RegistryHive hive,
        RegistryView runView,
        string runSubKey,
        string approvedSubKey,
        string source,
        bool needsAdmin)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, runView);
            using var runKey = baseKey.OpenSubKey(runSubKey, false);
            if (runKey == null) return;

            using var approvedBase = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var approvedKey = approvedBase.OpenSubKey(approvedSubKey, false);

            foreach (string valName in runKey.GetValueNames())
            {
                if (string.IsNullOrEmpty(valName)) continue;
                string cmd = runKey.GetValue(valName)?.ToString() ?? "";
                byte[] blob = approvedKey?.GetValue(valName) as byte[];
                bool enabled = IsEnabledBlob(blob);
                items.Add(new StartupEntry(valName, cmd, source, enabled, needsAdmin, valName, ReadPublisher(cmd)));
            }
        }
        catch { }
    }

    static void ReadStartupFolder(
        List<StartupEntry> items,
        string folderPath,
        RegistryHive approvedHive,
        string approvedSubKey,
        string source,
        bool needsAdmin)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return;

            using var approvedBase = RegistryKey.OpenBaseKey(approvedHive, RegistryView.Registry64);
            using var approvedKey = approvedBase.OpenSubKey(approvedSubKey, false);

            foreach (string filePath in Directory.EnumerateFiles(folderPath))
            {
                string fileName = Path.GetFileName(filePath);
                if (string.Equals(fileName, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;

                string displayName = Path.GetFileNameWithoutExtension(fileName);
                if (string.IsNullOrEmpty(displayName)) displayName = fileName;

                byte[] blob = approvedKey?.GetValue(fileName) as byte[];
                bool enabled = IsEnabledBlob(blob);
                items.Add(new StartupEntry(displayName, filePath, source, enabled, needsAdmin, fileName, ReadPublisher(filePath)));
            }
        }
        catch { }
    }

    public static string ResolveFilePath(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return "";
        string expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        string candidate;
        if (expanded.StartsWith('"'))
        {
            int end = expanded.IndexOf('"', 1);
            candidate = end > 1 ? expanded[1..end] : expanded.Trim('"');
        }
        else if (File.Exists(expanded))
        {
            candidate = expanded;
        }
        else
        {
            int sp = expanded.IndexOf(' ');
            candidate = sp > 0 ? expanded[..sp] : expanded;
        }
        return File.Exists(candidate) ? candidate : "";
    }

    static string ReadPublisher(string command)
    {
        string path = ResolveFilePath(command);
        if (string.IsNullOrEmpty(path)) return "";
        return PublisherCache.GetOrAdd(path, p =>
        {
            try
            {
                return FileVersionInfo.GetVersionInfo(p).CompanyName?.Trim() ?? "";
            }
            catch
            {
                return "";
            }
        });
    }
}
