using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;

namespace ZaxLet;

public sealed record ConnRow(
    string Proto,
    string Local,
    int LocalPort,
    string Remote,
    int RemotePort,
    string State,
    int Pid);

public static class NetTable
{
    const int AfInet = 2;
    const int AfInet6 = 23;
    const int TcpTableOwnerPidAll = 5;
    const int UdpTableOwnerPidAll = 1;
    const uint ErrorInsufficientBuffer = 122;

    const int SizeTcp4Row = 24;
    const int SizeTcp6Row = 56;
    const int SizeUdp4Row = 12;
    const int SizeUdp6Row = 28;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int pdwSize,
        bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern uint GetExtendedUdpTable(
        IntPtr pUdpTable,
        ref int pdwSize,
        bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);

    public static List<ConnRow> List()
    {
        var rows = new List<ConnRow>();
        try
        {
            ReadTcp4(rows);
            ReadTcp6(rows);
            ReadUdp4(rows);
            ReadUdp6(rows);
        }
        catch
        {
        }
        return rows;
    }

    static void ReadTcp4(List<ConnRow> rows)
    {
        ReadTable(true, AfInet, TcpTableOwnerPidAll, (buf, count) =>
        {
            IntPtr row = IntPtr.Add(buf, 4);
            for (int i = 0; i < count; i++, row = IntPtr.Add(row, SizeTcp4Row))
            {
                int state = Marshal.ReadInt32(row, 0);
                uint localAddr = (uint)Marshal.ReadInt32(row, 4);
                int localPort = NetworkPort(Marshal.ReadInt32(row, 8));
                uint remoteAddr = (uint)Marshal.ReadInt32(row, 12);
                int remotePort = NetworkPort(Marshal.ReadInt32(row, 16));
                int pid = Marshal.ReadInt32(row, 20);

                rows.Add(new ConnRow(
                    "TCP",
                    FormatIpv4(localAddr),
                    localPort,
                    FormatIpv4(remoteAddr),
                    remotePort,
                    TcpState(state),
                    pid));
            }
        });
    }

    static void ReadTcp6(List<ConnRow> rows)
    {
        var addrBuf = new byte[16];
        ReadTable(true, AfInet6, TcpTableOwnerPidAll, (buf, count) =>
        {
            IntPtr row = IntPtr.Add(buf, 4);
            for (int i = 0; i < count; i++, row = IntPtr.Add(row, SizeTcp6Row))
            {
                Marshal.Copy(row, addrBuf, 0, 16);
                string local = FormatIpv6(addrBuf);
                int localPort = NetworkPort(Marshal.ReadInt32(row, 0x14));

                Marshal.Copy(IntPtr.Add(row, 0x18), addrBuf, 0, 16);
                string remote = FormatIpv6(addrBuf);
                int remotePort = NetworkPort(Marshal.ReadInt32(row, 0x2C));

                int state = Marshal.ReadInt32(row, 0x30);
                int pid = Marshal.ReadInt32(row, 0x34);

                rows.Add(new ConnRow(
                    "TCP6",
                    local,
                    localPort,
                    remote,
                    remotePort,
                    TcpState(state),
                    pid));
            }
        });
    }

    static void ReadUdp4(List<ConnRow> rows)
    {
        ReadTable(false, AfInet, UdpTableOwnerPidAll, (buf, count) =>
        {
            IntPtr row = IntPtr.Add(buf, 4);
            for (int i = 0; i < count; i++, row = IntPtr.Add(row, SizeUdp4Row))
            {
                uint localAddr = (uint)Marshal.ReadInt32(row, 0);
                int localPort = NetworkPort(Marshal.ReadInt32(row, 4));
                int pid = Marshal.ReadInt32(row, 8);

                rows.Add(new ConnRow(
                    "UDP",
                    FormatIpv4(localAddr),
                    localPort,
                    string.Empty,
                    0,
                    string.Empty,
                    pid));
            }
        });
    }

    static void ReadUdp6(List<ConnRow> rows)
    {
        var addrBuf = new byte[16];
        ReadTable(false, AfInet6, UdpTableOwnerPidAll, (buf, count) =>
        {
            IntPtr row = IntPtr.Add(buf, 4);
            for (int i = 0; i < count; i++, row = IntPtr.Add(row, SizeUdp6Row))
            {
                Marshal.Copy(row, addrBuf, 0, 16);
                string local = FormatIpv6(addrBuf);
                int localPort = NetworkPort(Marshal.ReadInt32(row, 0x14));
                int pid = Marshal.ReadInt32(row, 0x18);

                rows.Add(new ConnRow(
                    "UDP6",
                    local,
                    localPort,
                    string.Empty,
                    0,
                    string.Empty,
                    pid));
            }
        });
    }

    static void ReadTable(bool tcp, int af, int tableClass, Action<IntPtr, int> parse)
    {
        int size = 0;
        uint ret = tcp
            ? GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, tableClass, 0)
            : GetExtendedUdpTable(IntPtr.Zero, ref size, false, af, tableClass, 0);

        if (ret != ErrorInsufficientBuffer || size <= 0) return;

        for (int attempt = 0; attempt < 4; attempt++)
        {
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                ret = tcp
                    ? GetExtendedTcpTable(buf, ref size, false, af, tableClass, 0)
                    : GetExtendedUdpTable(buf, ref size, false, af, tableClass, 0);

                if (ret == 0)
                {
                    int count = Marshal.ReadInt32(buf, 0);
                    if (count > 0)
                        parse(buf, count);
                    return;
                }

                if (ret != ErrorInsufficientBuffer || size <= 0)
                    return;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
    }

    static int NetworkPort(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);

    static string FormatIpv4(uint addr) => new IPAddress(addr).ToString();

    static string FormatIpv6(byte[] addr) => new IPAddress(addr).ToString();

    static string TcpState(int state) => state switch
    {
        1 => "CLOSED",
        2 => "LISTEN",
        3 => "SYN_SENT",
        4 => "SYN_RCVD",
        5 => "ESTABLISHED",
        6 => "FIN_WAIT1",
        7 => "FIN_WAIT2",
        8 => "CLOSE_WAIT",
        9 => "CLOSING",
        10 => "LAST_ACK",
        11 => "TIME_WAIT",
        12 => "DELETE_TCB",
        _ => string.Empty
    };
}
