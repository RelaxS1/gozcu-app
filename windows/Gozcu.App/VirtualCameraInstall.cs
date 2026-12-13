using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Gozcu.Core;

namespace Gozcu.App;

static class VirtualCameraInstall
{
    public static string? Installed()
    {
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\SplitCam.exe");
            if (key?.GetValue(null) is string path && File.Exists(path)) return path;
        }
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var path = Path.Combine(Environment.GetFolderPath(folder), "SplitCam", "SplitCam.exe");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public static async Task InstallRetryingDownloadAsync(CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { await InstallAsync(ct); return; }
            catch (HttpRequestException e) when (attempt < 2 &&
                (e.StatusCode is null || (int)e.StatusCode >= 500))
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt + 1), ct);
            }
        }
    }

    public static async Task InstallAsync(CancellationToken ct)
    {
        if (Installed() is not null) return;
        var url = new Uri(ToolboxCatalog.Shared.VirtualCamera.WindowsInstaller);
        var file = Path.Combine(Path.GetTempPath(), $"Gozcu-SplitCam-{Guid.NewGuid():N}.msi");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri is not { Scheme: "https" } final || final.Host != url.Host)
                throw new InvalidDataException("SplitCam indirme adresi doğrulanamadı.");

            await using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await response.Content.CopyToAsync(output, ct);

            string literal = file.Replace("'", "''");
            string script = $"$s = Get-AuthenticodeSignature -LiteralPath '{literal}'; if ($s.Status -ne 'Valid' -or $s.SignerCertificate.Subject -notmatch 'URBAN SOFTWARE DOO') {{ exit 1 }}";
            var verified = await VideoProcess.RunAsync(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                ["-NoProfile", "-NonInteractive", "-Command", script], ct);
            if (verified.ExitCode != 0) throw new InvalidDataException("SplitCam yükleyicisinin imzası doğrulanamadı.");

            var setup = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            foreach (var argument in new[] { "/i", file, "/qn", "/norestart" }) setup.ArgumentList.Add(argument);
            using var process = Process.Start(setup) ?? throw new InvalidOperationException("Windows Installer başlatılamadı.");
            await process.WaitForExitAsync();
            if (process.ExitCode is 3010 or 1641) throw new InvalidOperationException("Kamera sürücüsünü tamamlamak için Windows’u yeniden başlat.");
            if (process.ExitCode != 0) throw new InvalidOperationException($"Windows Installer kodu: {process.ExitCode}");
            if (Installed() is null) throw new InvalidOperationException("Kurulum tamamlandı ancak SplitCam bu bilgisayarda bulunamadı.");
        }
        finally { try { File.Delete(file); } catch (IOException) { } }
    }

    delegate bool WindowCallback(IntPtr window, IntPtr state);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(WindowCallback callback, IntPtr state);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll")]
    static extern int GetWindowTextLengthW(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr window, int command);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);

    static IntPtr hiddenWindow;
    static uint hiddenProcess;

    public static void HideWindow()
    {
        if (Installed() is not { } path) return;
        var running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        try
        {
            var ids = new HashSet<uint>();
            foreach (var process in running)
            {
                try
                {
                    if (string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase))
                        ids.Add((uint)process.Id);
                }
                catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var processId);
                const uint owner = 4;
                if (!ids.Contains(processId) || !IsWindowVisible(window) ||
                    GetWindow(window, owner) != IntPtr.Zero || GetWindowTextLengthW(window) == 0) return true;
                if (ShowWindowAsync(window, 0))
                {
                    hiddenWindow = window;
                    hiddenProcess = processId;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
        }
        finally { foreach (var process in running) process.Dispose(); }
    }

    public static void Open(bool hidden)
    {
        if (Installed() is not { } path) return;
        if (!hidden && hiddenWindow != IntPtr.Zero)
        {
            GetWindowThreadProcessId(hiddenWindow, out uint owner);
            if (owner == hiddenProcess && owner != 0)
            {
                ShowWindowAsync(hiddenWindow, 9);
                SetForegroundWindow(hiddenWindow);
                hiddenWindow = IntPtr.Zero;
                return;
            }
            hiddenWindow = IntPtr.Zero;
        }
        if (hidden)
        {
            var running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
            try { if (running.Length > 0) return; }
            finally { foreach (var process in running) process.Dispose(); }
        }
        using var launched = Process.Start(new ProcessStartInfo(path)
        {
            WorkingDirectory = Path.GetDirectoryName(path)!,
            UseShellExecute = true,
            WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
        });
    }
}
