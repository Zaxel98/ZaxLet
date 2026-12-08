using System;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ZaxLet;

/// <summary>Remote mouse/keyboard input injector for PC control from phone, strictly gated by AllowPhoneControlPc (OFF by default).</summary>
public static class PcInput
{
    public static bool CanControl(bool? overrideSetting = null) => ShareRules.CanControlPc(Settings.Cur.AllowPhoneControlPc, overrideSetting);

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public InputUnion U; }
    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);

    public static void Handle(string json)
    {
        if (!CanControl() || string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var t = r.TryGetProperty("t", out var tp) ? tp.GetString() : "";
            switch (t)
            {
                case "tap":
                case "move":
                {
                    double nx = Math.Clamp(r.GetProperty("x").GetDouble(), 0, 1);
                    double ny = Math.Clamp(r.GetProperty("y").GetDouble(), 0, 1);
                    int ax = (int)Math.Round(nx * 65535), ay = (int)Math.Round(ny * 65535);
                    if (t == "move") SendMouse(ax, ay, 0, 0x8001);
                    else SendMouse(ax, ay, 0, 0x8001 | 0x0002 | 0x0004);
                    break;
                }
                case "rclick":
                {
                    double nx = Math.Clamp(r.GetProperty("x").GetDouble(), 0, 1);
                    double ny = Math.Clamp(r.GetProperty("y").GetDouble(), 0, 1);
                    SendMouse((int)Math.Round(nx * 65535), (int)Math.Round(ny * 65535), 0, 0x8001 | 0x0008 | 0x0010);
                    break;
                }
                case "scroll":
                {
                    int dy = r.TryGetProperty("dy", out var dp) ? dp.GetInt32() : 0;
                    if (dy != 0) SendMouse(0, 0, (uint)(dy * 120), 0x0800);
                    break;
                }
                case "key":
                {
                    var k = r.TryGetProperty("k", out var kp) ? kp.GetString() : "";
                    ushort vk = k switch { "enter" => 0x0D, "backspace" => 0x08, "esc" => 0x1B, "tab" => 0x09, _ => 0 };
                    if (vk != 0) SendVk(vk);
                    break;
                }
                case "text":
                {
                    var s = r.TryGetProperty("s", out var sp) ? sp.GetString() : "";
                    if (!string.IsNullOrEmpty(s)) foreach (char ch in s) SendUnicode(ch);
                    break;
                }
            }
        }
        catch { }
    }

    static void SendMouse(int ax, int ay, uint data, uint flags)
    {
        var inp = new[] { new INPUT { type = 0, U = new InputUnion { mi = new MOUSEINPUT { dx = ax, dy = ay, mouseData = data, dwFlags = flags } } } };
        SendInput(1, inp, Marshal.SizeOf<INPUT>());
    }

    static void SendVk(ushort vk)
    {
        var inp = new[]
        {
            new INPUT { type = 1, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk } } },
            new INPUT { type = 1, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = 0x0002 } } },
        };
        SendInput(2, inp, Marshal.SizeOf<INPUT>());
    }

    static void SendUnicode(char ch)
    {
        var inp = new[]
        {
            new INPUT { type = 1, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004 } } },
            new INPUT { type = 1, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0006 } } },
        };
        SendInput(2, inp, Marshal.SizeOf<INPUT>());
    }
}
