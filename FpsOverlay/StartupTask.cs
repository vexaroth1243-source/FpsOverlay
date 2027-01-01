using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace FpsOverlay;

/// <summary>
/// "Windows ile başlat" için Görev Zamanlayıcı görevi.
/// Uygulama yönetici hakkı istediği için klasik Run kaydı çalışmaz (Windows onay penceresi
/// gerektiren uygulamaları oturum açılışında sessizce atlar); bu görev "en yüksek ayrıcalıkla"
/// ve onay istemeden başlar.
/// </summary>
public static class StartupTask
{
    private const string TaskName = "FpsOverlay";

    public static bool IsEnabled() => Run("/Query /TN " + TaskName, out _) == 0;

    public static bool SetEnabled(bool on, out string error)
    {
        error = "";
        if (!on)
        {
            int del = Run("/Delete /TN " + TaskName + " /F", out error);
            // görev zaten yoksa da sorun değil
            return del == 0 || !IsEnabled();
        }

        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            error = "Uygulama yolu bulunamadı.";
            return false;
        }

        string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name) ?? "";
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{user}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(exe)}</Command>
                  <Arguments>--tray</Arguments>
                  <WorkingDirectory>{SecurityElement.Escape(Path.GetDirectoryName(exe) ?? "")}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;

        string tmp = Path.Combine(Path.GetTempPath(), "FpsOverlay-task.xml");
        try
        {
            File.WriteAllText(tmp, xml, Encoding.Unicode);   // UTF-16
            int code = Run("/Create /TN " + TaskName + " /XML \"" + tmp + "\" /F", out error);
            return code == 0;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    private static int Run(string args, out string error)
    {
        error = "";
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (p == null) { error = "schtasks başlatılamadı."; return -1; }

            string err = p.StandardError.ReadToEnd();
            p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(15000)) { error = "Zaman aşımı."; return -1; }
            if (p.ExitCode != 0) error = string.IsNullOrWhiteSpace(err) ? "Çıkış kodu " + p.ExitCode : err.Trim();
            return p.ExitCode;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return -1;
        }
    }
}
