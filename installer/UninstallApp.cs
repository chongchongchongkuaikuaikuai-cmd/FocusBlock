using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

[assembly: AssemblyTitle("FocusBlock 卸载程序")]
[assembly: AssemblyDescription("卸载 FocusBlock 桌面番茄与硬件监控")]
[assembly: AssemblyProduct("FocusBlock")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace FocusBlockUninstall
{
    public static class Program
    {
        public const string UninstallRegPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\FocusBlock";

        [STAThread]
        public static int Main(string[] args)
        {
            bool silent = false;
            bool removePawnIo = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string u = (args[i] ?? "").ToUpperInvariant();
                    if (u == "/S" || u == "-S" || u == "/SILENT") silent = true;
                    else if (u == "/REMOVEPAWNIO") removePawnIo = true;
                }
            }

            string installDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');

            if (silent)
            {
                try
                {
                    RunUninstall(installDir, true, removePawnIo);
                    return 0;
                }
                catch { return 1; }
            }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            UninstallWindow win = new UninstallWindow(installDir);
            app.Run(win);
            return 0;
        }

        public static void RunUninstall(string installDir, bool removeConfig, bool removePawnIo)
        {
            // 1. Stop running FocusBlock
            try
            {
                Process[] procs = Process.GetProcessesByName("FocusBlock");
                foreach (Process p in procs)
                {
                    try
                    {
                        if (!p.HasExited)
                        {
                            p.CloseMainWindow();
                            if (!p.WaitForExit(1200)) p.Kill();
                            p.WaitForExit(2000);
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
                Thread.Sleep(250);
            }
            catch { }

            // 2. Remove Scheduled Task & HKCU Run entry
            RunCommandHidden("schtasks.exe", "/Delete /TN \"FocusBlock_AutoStart\" /F", 6000);
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key != null && key.GetValue("FocusBlock") != null)
                        key.DeleteValue("FocusBlock", false);
                }
            }
            catch { }

            // 3. Remove Desktop & Start Menu shortcuts
            try
            {
                string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "FocusBlock.lnk");
                if (File.Exists(desktopLnk)) File.Delete(desktopLnk);
            }
            catch { }
            try
            {
                string startGroup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "FocusBlock");
                if (Directory.Exists(startGroup)) Directory.Delete(startGroup, true);
            }
            catch { }

            // 4. Remove Uninstall registry key
            try
            {
                Registry.LocalMachine.DeleteSubKeyTree(UninstallRegPath, false);
            }
            catch { }

            // 5. Optionally remove LocalAppData fallback config
            if (removeConfig)
            {
                try
                {
                    string localCfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FocusBlock");
                    if (Directory.Exists(localCfgDir)) Directory.Delete(localCfgDir, true);
                }
                catch { }
            }

            // 6. Optionally uninstall PawnIO
            if (removePawnIo)
            {
                try
                {
                    string pawnUninst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO", "uninstall.exe");
                    if (File.Exists(pawnUninst))
                    {
                        RunCommandHidden(pawnUninst, "-silent", 60000);
                    }
                }
                catch { }
            }

            // 7. Delete program files (leave self-delete cmd to remove Uninstall.exe + dir)
            try
            {
                string exeFile = Path.Combine(installDir, "FocusBlock.exe");
                if (File.Exists(exeFile)) File.Delete(exeFile);
                string libsDir = Path.Combine(installDir, "libs");
                if (Directory.Exists(libsDir)) Directory.Delete(libsDir, true);
                if (removeConfig)
                {
                    string iniFile = Path.Combine(installDir, "focusblock.ini");
                    if (File.Exists(iniFile)) File.Delete(iniFile);
                }
            }
            catch { }

            // Schedule self-cleanup after exit (only if installDir looks safe and non-root)
            if (!string.IsNullOrEmpty(installDir) && installDir.Length > 6)
            {
                string selfExe = Process.GetCurrentProcess().MainModule.FileName;
                string cmdArgs = removeConfig
                    ? "/C ping 127.0.0.1 -n 3 >nul & del /f /q \"" + selfExe + "\" >nul 2>&1 & rmdir /s /q \"" + installDir + "\" >nul 2>&1"
                    : "/C ping 127.0.0.1 -n 3 >nul & del /f /q \"" + selfExe + "\" >nul 2>&1 & rmdir \"" + installDir + "\" >nul 2>&1";
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", cmdArgs);
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    psi.WorkingDirectory = Path.GetTempPath();
                    Process.Start(psi);
                }
                catch { }
            }
        }

        private static int RunCommandHidden(string fileName, string arguments, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = fileName;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return -1;
                    p.WaitForExit(timeoutMs);
                    return p.HasExited ? p.ExitCode : -2;
                }
            }
            catch { return -1; }
        }
    }

    public class UninstallWindow : Window
    {
        private string _installDir;
        private CheckBox _chkRemoveConfig;
        private CheckBox _chkRemovePawnIo;
        private Button _btnUninstall;

        public UninstallWindow(string installDir)
        {
            _installDir = installDir;
            Title = "卸载 FocusBlock";
            Width = 440;
            Height = 270;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));

            StackPanel root = new StackPanel { Margin = new Thickness(24, 20, 24, 18) };
            root.Children.Add(new TextBlock
            {
                Text = "确定要卸载 FocusBlock 吗？",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Margin = new Thickness(0, 0, 0, 8)
            });
            root.Children.Add(new TextBlock
            {
                Text = "将关闭程序并移除快捷方式、开机自启任务及以下目录：\n" + installDir,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14)
            });

            _chkRemoveConfig = new CheckBox
            {
                Content = "同时删除个人配置文件 (focusblock.ini)",
                IsChecked = true,
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                FontSize = 12.5,
                Margin = new Thickness(0, 4, 0, 6)
            };
            _chkRemovePawnIo = new CheckBox
            {
                Content = "同时卸载 PawnIO 硬件传感器驱动（如其他监控软件共用请勿勾选）",
                IsChecked = false,
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                FontSize = 12,
                Margin = new Thickness(0, 2, 0, 18)
            };
            root.Children.Add(_chkRemoveConfig);
            root.Children.Add(_chkRemovePawnIo);

            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button btnCancel = new Button
            {
                Content = "取消",
                Width = 82,
                Height = 32,
                Margin = new Thickness(0, 0, 10, 0),
                Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btnCancel.Click += delegate { Close(); };

            _btnUninstall = new Button
            {
                Content = "确认卸载",
                Width = 100,
                Height = 32,
                FontWeight = FontWeights.Bold,
                Background = new SolidColorBrush(Color.FromRgb(239, 68, 68)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            _btnUninstall.Click += OnUninstallClick;

            btns.Children.Add(btnCancel);
            btns.Children.Add(_btnUninstall);
            root.Children.Add(btns);
            Content = root;
        }

        private void OnUninstallClick(object sender, RoutedEventArgs e)
        {
            _btnUninstall.IsEnabled = false;
            _btnUninstall.Content = "卸载中...";
            bool rmCfg = _chkRemoveConfig.IsChecked == true;
            bool rmPawn = _chkRemovePawnIo.IsChecked == true;
            Program.RunUninstall(_installDir, rmCfg, rmPawn);
            MessageBox.Show(this, "FocusBlock 已成功卸载。", "卸载完成", MessageBoxButton.OK, MessageBoxImage.Information);
            Close();
        }
    }
}
