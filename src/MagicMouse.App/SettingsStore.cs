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
        try
        {
            if (File.Exists(FilePath)) return Settings.FromJson(File.ReadAllText(FilePath));
        }
        catch (Exception)
        {
            // Corrupt file: fall back to defaults instead of refusing to start.
        }
        return new Settings();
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
