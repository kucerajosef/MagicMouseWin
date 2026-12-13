using MagicMouse.Core;
using Microsoft.Win32;

namespace MagicMouse.App;

public static class SettingsStore
{
    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MagicMouseWin");
    private static string FilePath => Path.Combine(Folder, "settings.json");

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "MagicMouseWin";

    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            if (File.Exists(FilePath)) s = Settings.FromJson(File.ReadAllText(FilePath));
        }
        catch (Exception)
        {
            // Corrupt file: fall back to defaults instead of refusing to start.
        }
        // The Run key is the truth: the installer may have set it ("Start when I sign in").
        s.StartWithWindows = AutostartRegistered();
        return s;
    }

    private static bool AutostartRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) is not null;
    }

    public static void Save(Settings s)
    {
        Directory.CreateDirectory(Folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, s.ToJson());
        File.Move(tmp, FilePath, overwrite: true);
        ApplyAutostart(s.StartWithWindows);
    }

    private static void ApplyAutostart(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(RunValue, $"\"{Environment.ProcessPath}\"");
        else if (key.GetValue(RunValue) is not null) key.DeleteValue(RunValue);
    }
}
