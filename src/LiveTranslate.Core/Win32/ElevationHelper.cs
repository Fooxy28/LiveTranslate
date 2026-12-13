using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace LiveTranslate.Core.Win32;

public static class ElevationHelper
{
    public static bool IsCurrentProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Detects whether a target window belongs to an elevated (Administrator) process.
    /// When the target is elevated and our app is not, Windows UIPI blocks SendInput.
    /// </summary>
    public static bool IsWindowElevated(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return false;

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
            return false;

        IntPtr hProcess = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, pid);
        if (hProcess == IntPtr.Zero)
        {
            // Access denied on OpenProcess from a non-elevated process strongly indicates elevation/protected process.
            int err = Marshal.GetLastWin32Error();
            return err == 5 && !IsCurrentProcessElevated();
        }

        try
        {
            if (!NativeMethods.OpenProcessToken(hProcess, NativeMethods.TokenQuery, out IntPtr hToken))
            {
                int err = Marshal.GetLastWin32Error();
                return err == 5 && !IsCurrentProcessElevated();
            }

            try
            {
                int size = Marshal.SizeOf<NativeMethods.TokenElevation>();
                if (NativeMethods.GetTokenInformation(hToken, NativeMethods.TokenElevationClass, out var elevation, size, out _))
                {
                    return elevation.TokenIsElevated != 0;
                }
                return false;
            }
            finally
            {
                NativeMethods.CloseHandle(hToken);
            }
        }
        finally
        {
            NativeMethods.CloseHandle(hProcess);
        }
    }

    public static bool IsUipiBlockedForTarget(IntPtr targetHwnd) =>
        !IsCurrentProcessElevated() && IsWindowElevated(targetHwnd);

    public static bool RestartAsAdministrator()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
                return false;

            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            };

            Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
