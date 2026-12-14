using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace ZaxLet;

/// <summary>Reads active network/Tailscale/DNS state, probes DNS servers, and applies DNS settings via netsh.</summary>
public static class NetDns
{
    public sealed record NetState(string Adapter, string LocalIp, string TailscaleIp, string DnsText, bool IsDhcp = false, string PrimaryDns = "", string SecondaryDns = "");
    public sealed record DnsResult(bool Ok, string Message, NetState State = null);

    public static readonly (string Label, string Primary, string Secondary)[] Presets =
    {
        ("DHCP", "", ""),
        ("Cloudflare", "1.1.1.1", "1.0.0.1"),
        ("Google", "8.8.8.8", "8.8.4.4"),
        ("AdGuard", "94.140.14.14", "94.140.15.15"),
    };

    public static bool IsValidIpv4(string ip) =>
        !string.IsNullOrWhiteSpace(ip) && IPAddress.TryParse(ip.Trim(), out var a) && a.AddressFamily == AddressFamily.InterNetwork;

    public static bool IsSafeAdapterName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(new[] { '"', '&', '|', '>', '<', '^', '\r', '\n' }) < 0;

    static bool IsDhcpDns(string interfaceId, int dnsCount)
    {
        if (OperatingSystem.IsWindows() && !string.IsNullOrEmpty(interfaceId))
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{interfaceId}");
                if (k != null)
                {
                    var ns = k.GetValue("NameServer") as string;
                    return string.IsNullOrWhiteSpace(ns);
                }
            }
            catch { }
        }
        return dnsCount == 0;
    }

    public static NetState Read()
    {
        string adapter = "", localIp = "", tailIp = "", dnsText = "DHCP / —", primaryDns = "", secondaryDns = "";
        bool isDhcp = false;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var ip = nic.GetIPProperties();
                var v4 = ip.UnicastAddresses.Select(u => u.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (v4 == null) continue;
                // Only treat Tailscale as connected when it holds a valid 100.64.0.0/10 address
                if (ShareRules.IsTailscale(v4))
                {
                    if (tailIp == "") tailIp = v4.ToString();
                    continue;
                }
                if (nic.Name.Contains("Tailscale", StringComparison.OrdinalIgnoreCase)) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                if (adapter == "" && ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(g.Address)))
                {
                    adapter = nic.Name;
                    localIp = v4.ToString();
                    var dns = ip.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList();
                    if (dns.Count > 0)
                    {
                        primaryDns = dns[0];
                        if (dns.Count > 1) secondaryDns = dns[1];
                        dnsText = string.Join(", ", dns);
                    }
                    isDhcp = IsDhcpDns(nic.Id, dns.Count);
                }
            }
        }
        catch { }
        return new NetState(adapter, localIp, tailIp, dnsText, isDhcp, primaryDns, secondaryDns);
    }

    /// <summary>Sends a minimal DNS query over UDP port 53 to measure reachability and latency.</summary>
    public static async Task<(bool Ok, int LatencyMs)> ProbeDnsAsync(string ip, int timeoutMs = 1500, CancellationToken ct = default)
    {
        if (!IsValidIpv4(ip) || !IPAddress.TryParse(ip.Trim(), out var addr))
            return (false, -1);

        // Minimal standard DNS query: ID=0x5A58, RD=1, QDCOUNT=1, QNAME=".", QTYPE=NS (2), QCLASS=IN (1)
        byte[] query = { 0x5A, 0x58, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00, 0x01 };
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Connect(addr, 53);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);

            var sw = Stopwatch.StartNew();
            await udp.SendAsync(query, timeoutCts.Token).ConfigureAwait(false);
            var res = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();

            if (res.Buffer.Length >= 12 && res.Buffer[0] == 0x5A && res.Buffer[1] == 0x58)
                return (true, (int)Math.Max(1, sw.ElapsedMilliseconds));
            return (false, -1);
        }
        catch
        {
            return (false, -1);
        }
    }

    /// <summary>Applies static or DHCP DNS via elevated netsh and verifies the adapter's DNS afterwards.</summary>
    public static async Task<DnsResult> ApplyDnsAsync(string adapter, string primary, string secondary, CancellationToken ct = default)
    {
        if (!IsSafeAdapterName(adapter))
            return new DnsResult(false, L.T("Nama adaptor tidak valid."));

        bool wantDhcp = string.IsNullOrWhiteSpace(primary);
        string p1 = primary?.Trim() ?? "";
        string p2 = secondary?.Trim() ?? "";
        string cmd;

        if (wantDhcp)
        {
            cmd = $"netsh interface ipv4 set dnsservers name=\"{adapter}\" source=dhcp && ipconfig /flushdns";
        }
        else
        {
            if (!IsValidIpv4(p1) || (!string.IsNullOrEmpty(p2) && !IsValidIpv4(p2)))
                return new DnsResult(false, L.T("Alamat IP DNS tidak valid."));

            cmd = $"netsh interface ipv4 set dnsservers name=\"{adapter}\" source=static address={p1} validate=no";
            if (!string.IsNullOrEmpty(p2))
                cmd += $" && netsh interface ipv4 add dnsservers name=\"{adapter}\" address={p2} index=2 validate=no";
            cmd += " && ipconfig /flushdns";
        }

        Process proc;
        try
        {
            proc = Process.Start(new ProcessStartInfo("cmd.exe", $"/c {cmd}")
            {
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (proc == null)
                return new DnsResult(false, L.T("Gagal memulai proses administrator."));
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new DnsResult(false, L.T("Dibatalkan (izin UAC ditolak)."));
        }
        catch (Exception ex)
        {
            return new DnsResult(false, L.F("Gagal menerapkan DNS: {0}", ex.Message));
        }

        using (proc)
        {
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { if (!proc.HasExited) proc.Kill(); } catch { }
                return new DnsResult(false, L.T("Waktu penerapan DNS habis."));
            }

            if (proc.ExitCode != 0)
                return new DnsResult(false, L.F("Perintah netsh gagal (kode {0}).", proc.ExitCode));
        }

        // Poll briefly until NetworkInterface/registry reflects the updated DNS configuration
        NetState st = Read();
        for (int i = 0; i < 6; i++)
        {
            bool verified = wantDhcp
                ? st.IsDhcp
                : !st.IsDhcp
                    && string.Equals(st.PrimaryDns, p1, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(st.SecondaryDns, p2, StringComparison.OrdinalIgnoreCase);
            if (verified)
            {
                string okMsg = wantDhcp
                    ? L.F("DNS otomatis (DHCP) aktif: {0} ✓", st.DnsText)
                    : L.F("DNS diterapkan: {0} ✓", st.DnsText);
                return new DnsResult(true, okMsg, st);
            }
            await Task.Delay(150, ct).ConfigureAwait(false);
            st = Read();
        }

        return new DnsResult(false, L.F("DNS adaptor belum sesuai (saat ini: {0}).", st.DnsText), st);
    }

    public static async Task<DnsResult> FlushDnsAsync(CancellationToken ct = default)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("ipconfig", "/flushdns")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (proc == null)
                return new DnsResult(false, L.T("Gagal membersihkan cache DNS."));

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

            return proc.ExitCode == 0
                ? new DnsResult(true, L.T("Cache DNS dibersihkan ✓"))
                : new DnsResult(false, L.F("Gagal membersihkan cache DNS (kode {0}).", proc.ExitCode));
        }
        catch (Exception ex)
        {
            return new DnsResult(false, L.F("Gagal membersihkan cache DNS: {0}", ex.Message));
        }
    }
}
