using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AreaDown.App;

internal static class Program
{
    private const string AppUserModelId = YouTubeAppIdentity.AppUserModelId;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [STAThread]
    private static void Main()
    {
        _ = SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

internal static class YouTubeAppIdentity
{
    public const string AppUserModelId = "com.voryda.down";
    public const string HttpReferer = "https://com.voryda.down/";
}
