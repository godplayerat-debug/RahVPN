using System;
using System.Threading;
using System.Windows.Forms;

namespace Rah;

internal static class Program
{
	[System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);

	[System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)] static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);
	[System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
	/// <summary>
	/// معماری واقعی ویندوز. برنامه x64 است و روی ویندوز ARM شبیه‌سازی می‌شود؛ آنجا RuntimeInformation.OSArchitecture «X64» می‌گوید
	/// و بستهٔ ARM64 به‌اشتباه «نسخهٔ اشتباه» نشان می‌داد. IsWow64Process2 (ویندوز ۱۰ ۱۷۰۹+) معماری بومی را می‌دهد.
	/// </summary>
	static bool OsIsArm64()
	{
		try { if (IsWow64Process2(GetCurrentProcess(), out _, out ushort native)) return native == 0xAA64; } catch { }
		return System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64;
	}

	/// <summary>اگر موتورهای بسته برای معماری دیگری باشند (مثلاً نسخهٔ ARM روی ویندوز معمولی)، پیام روشن بده.</summary>
	internal static string ArchProblem()
	{
		try
		{
			var exe = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engines", "sing-box.exe");
			if (!System.IO.File.Exists(exe)) return null;
			using var f = System.IO.File.OpenRead(exe); var b = new byte[4096]; f.Read(b, 0, b.Length);
			int o = BitConverter.ToInt32(b, 0x3c); ushort machine = BitConverter.ToUInt16(b, o + 4);
			bool armPkg = machine == 0xAA64;
			if (armPkg && !OsIsArm64())
				return "این بستهٔ «ARM64» است ولی ویندوز شما معمولی (x64) است.\nلطفاً فایل RahVPN-…-Windows-x64.zip را دانلود و اجرا کنید.";
		}
		catch { }
		return null;
	}

	[STAThread]
	static int Main(string[] args)
	{
		// v0.10.6 fix2: نمونهٔ کمکی کوتاه‌عمر برای فرستادن Ctrl+C به sing-box (بدون دست زدن به کنسول/هندل‌های برنامهٔ اصلی)
		if (args.Length == 2 && args[0] == "--ctrlc") return int.TryParse(args[1], out int pid) ? Proc.SendCtrlC(pid) : 3;
		using var m = new Mutex(true, "Global\\RahVpn.Single", out bool first);
		if (!first) { MessageBox.Show("راه از قبل باز است.", "راه"); return 0; }
		// پنجرهٔ خطای ویندوز (مثل «Machine Type Mismatch») برای پردازش‌های فرزند نشان داده نشود؛ خودمان پیام می‌دهیم
		try { SetErrorMode(0x0001 | 0x0002 | 0x8000); } catch { }
		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(false);
		Application.ThreadException += (s, e) => MessageBox.Show(e.Exception.Message, "راه");
		if (Array.IndexOf(args, "--split-ui") >= 0) { Split.Load(); Application.Run(new SplitForm()); return 0; } // برای تست/اسکرین‌شات
		var arch = ArchProblem();
		if (arch != null) { MessageBox.Show(arch, "راه — نسخهٔ اشتباه", MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading); return 0; }
		Application.Run(new MainForm());
		return 0;
	}
}
