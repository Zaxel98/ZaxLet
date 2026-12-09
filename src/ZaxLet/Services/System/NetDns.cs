using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ZaxLet;

/// <summary>Reads active network/Tailscale/DNS state and applies DNS presets via netsh.</summary>
public static class NetDns
{
    public sealed record NetState(string Adapter, string LocalIp, string TailscaleIp, string DnsText);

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

    public static NetState Read()
    {
        string adapter = "", localIp = "", tailIp = "", dnsText = "DHCP / —";
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var ip = nic.GetIPProperties();
                var v4 = ip.UnicastAddresses.Select(u => u.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (v4 == null) continue;
                if (ShareRules.IsTailscale(v4) || nic.Name.Contains("Tailscale", StringComparison.OrdinalIgnoreCase))
                {
                    if (tailIp == "") tailIp = v4.ToString();
                    continue;
                }
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                if (adapter == "" && ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(g.Address)))
                {
                    adapter = nic.Name;
                    localIp = v4.ToString();
                    var dns = ip.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList();
                    if (dns.Count > 0) dnsText = string.Join(", ", dns);
                }
            }
        }
        catch { }
        return new NetState(adapter, localIp, tailIp, dnsText);
    }

    public static bool ApplyDns(string adapter, string primary, string secondary)
    {
        if (!IsSafeAdapterName(adapter)) return false;
        string cmd;
        if (string.IsNullOrEmpty(primary))
            cmd = $"netsh interface ip set dns name=\"{adapter}\" source=dhcp && ipconfig /flushdns";
        else
        {
            if (!IsValidIpv4(primary) || (!string.IsNullOrEmpty(secondary) && !IsValidIpv4(secondary))) return false;
            cmd = $"netsh interface ip set dns name=\"{adapter}\" source=static addr={primary.Trim()}";
            if (!string.IsNullOrEmpty(secondary))
                cmd += $" && netsh interface ip add dns name=\"{adapter}\" addr={secondary.Trim()} index=2";
            cmd += " && ipconfig /flushdns";
        }
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c {cmd}") { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
            return true;
        }
        catch { return false; }
    }

    public static void FlushDns()
    {
        try { Process.Start(new ProcessStartInfo("ipconfig", "/flushdns") { UseShellExecute = false, CreateNoWindow = true }); }
        catch { }
    }
}
