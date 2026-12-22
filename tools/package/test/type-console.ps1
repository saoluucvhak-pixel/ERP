# Gõ một dòng chữ (rồi Enter) vào cửa sổ dòng lệnh của tiến trình khác, như người dùng gõ bàn phím. Dùng bởi installer-test.ps1.
param([Parameter(Mandatory)][int]$ProcessId, [AllowEmptyString()][string]$Text = "")
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Con {
  [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode)] public struct Rec { [FieldOffset(0)] public ushort Type; [FieldOffset(4)] public int Down; [FieldOffset(8)] public ushort Repeat; [FieldOffset(10)] public ushort Key; [FieldOffset(12)] public ushort Scan; [FieldOffset(14)] public char Char; [FieldOffset(16)] public uint State; }
  [DllImport("kernel32.dll")] static extern bool FreeConsole();
  [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(int pid);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr p, uint c, uint f, IntPtr t);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool WriteConsoleInputW(IntPtr h, Rec[] r, int n, out int w);
  public static int Type(int pid, string text) {
    FreeConsole();
    if (!AttachConsole(pid)) return Marshal.GetLastWin32Error();
    var h = CreateFile("CONIN$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
    foreach (var c in text + "\r") {
      var r = new Rec[2];
      for (int i = 0; i < 2; i++) r[i] = new Rec { Type = 1, Down = 1 - i, Repeat = 1, Key = c == '\r' ? (ushort)13 : (ushort)0, Char = c };
      int w; if (!WriteConsoleInputW(h, r, 2, out w)) return Marshal.GetLastWin32Error();
    }
    return 0;
  }
}
"@
exit [Con]::Type($ProcessId, $Text)
