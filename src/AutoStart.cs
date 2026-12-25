using System;
using Microsoft.Win32;

namespace PowerTray
{
    public static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "PowerTray";

        // 程式由 PowerTray.ps1 啟動（Smart App Control 會擋未簽章的 exe）。
        // 用 conhost --headless：Windows Terminal 當預設終端機時 -WindowStyle Hidden 無效，會留下一個關掉就結束程式的視窗
        public static string Command(string scriptPath)
        {
            return "conhost.exe --headless powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\"";
        }

        public static bool Matches(object regValue, string scriptPath)
        {
            string s = regValue as string;
            return s != null && string.Equals(s, Command(scriptPath), StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsEnabled(string scriptPath)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && Matches(k.GetValue(Name), scriptPath);
        }

        public static void Set(bool on, string scriptPath)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(Name, Command(scriptPath));
                else k.DeleteValue(Name, false);
            }
        }
    }
}
