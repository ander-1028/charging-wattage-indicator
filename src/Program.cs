using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PowerTray
{
    public static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        // 由 PowerTray.ps1 呼叫；scriptPath 用來設定開機自動啟動
        public static void Run(string scriptPath)
        {
            bool first;
            using (new Mutex(true, "PowerTray_SingleInstance", out first))
            {
                if (!first) return;
                SetProcessDPIAware(); // 依螢幕縮放用實際像素畫圖示，否則 150% 縮放時會糊
                Application.EnableVisualStyles();
                Application.Run(new TrayApp(scriptPath));
            }
        }
    }

    class TrayApp : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Sensors sensors = new Sensors();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly ToolStripMenuItem autoStart = new ToolStripMenuItem("開機自動啟動");
        readonly ToolStripLabel info = new ToolStripLabel(); // 選單最上面的耗電細項，每次更新時一起換
        readonly string scriptPath;
        IntPtr hIcon = IntPtr.Zero;

        public TrayApp(string scriptPath)
        {
            this.scriptPath = scriptPath;
            autoStart.Checked = AutoStart.IsEnabled(scriptPath);
            autoStart.Click += delegate
            {
                try { AutoStart.Set(!autoStart.Checked, this.scriptPath); }
                catch (Exception) { } // 寫不進登錄檔時，下一行會讓勾選狀態反映實際結果
                autoStart.Checked = AutoStart.IsEnabled(this.scriptPath);
            };
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add(info);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(autoStart);
            menu.Items.Add("結束", null, delegate { ExitThread(); });
            tray.ContextMenuStrip = menu;
            tray.MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                // shortcut: 呼叫 NotifyIcon 的私有方法，選單才會出現在圖示旁、點別處會收起；找不到時退回在滑鼠位置打開
                MethodInfo show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
                if (show != null) show.Invoke(tray, null);
                else menu.Show(Cursor.Position);
            };

            UpdateIcon();
            tray.Visible = true;
            timer.Interval = 2000;
            timer.Tick += delegate { UpdateIcon(); };
            timer.Start();
        }

        void UpdateIcon()
        {
            // 任何意外錯誤都不能冒出去：WinForms 會每 2 秒疊一個錯誤視窗
            try
            {
                Display d = Power.Compute(sensors.Read());
                IntPtr h = TrayIcon.Render(d.Text, d.Color, SystemInformation.SmallIconSize.Width);
                tray.Icon = Icon.FromHandle(h);
                tray.Text = d.Tooltip;
                info.Text = d.Tooltip;
                if (hIcon != IntPtr.Zero) TrayIcon.DestroyIcon(hIcon); // 換上新圖示後才釋放舊的，避免資源越用越多
                hIcon = h;
            }
            catch (Exception)
            {
                tray.Text = info.Text = "更新失敗，2 秒後重試";
            }
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            tray.Visible = false;
            tray.Dispose();
            base.ExitThreadCore();
        }
    }
}
