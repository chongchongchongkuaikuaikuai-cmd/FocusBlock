using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Microsoft.Win32;

[assembly: AssemblyTitle("FocusBlock 安装程序")]
[assembly: AssemblyDescription("FocusBlock 桌面番茄与硬件监控安装向导")]
[assembly: AssemblyProduct("FocusBlock")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace FocusBlockSetup
{
    public static class Program
    {
        public const string AppName = "FocusBlock";
        public const string DisplayName = "FocusBlock 桌面番茄与硬件监控";
        public const string AppVersion = "1.0.0";
        public const string UninstallRegPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\FocusBlock";
        public const string PayloadResourceName = "FocusBlock.payload.zip";

        [STAThread]
        public static int Main(string[] args)
        {
            bool silent = false;
            bool installPawnIo = true;
            bool createDesktop = true;
            bool createStartMenu = true;
            bool autoStart = true;
            bool launchAfter = true;
            string customDir = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] ?? "";
                    string u = a.ToUpperInvariant();
                    if (u == "/S" || u == "-S" || u == "/SILENT") silent = true;
                    else if (u == "/NOPAWNIO") installPawnIo = false;
                    else if (u == "/NODESKTOP") createDesktop = false;
                    else if (u == "/NOSTARTMENU") createStartMenu = false;
                    else if (u == "/NOAUTOSTART") autoStart = false;
                    else if (u == "/NOLAUNCH" || u == "/NOSTART") launchAfter = false;
                    else if (u.StartsWith("/DIR=")) customDir = a.Substring(5).Trim().Trim('"');
                }
            }

            string defaultDir = DetectExistingInstallDir();
            if (!string.IsNullOrEmpty(customDir)) defaultDir = customDir;
            if (string.IsNullOrEmpty(defaultDir))
            {
                defaultDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "FocusBlock");
            }

            if (silent)
            {
                try
                {
                    InstallOptions opt = new InstallOptions();
                    opt.InstallDir = defaultDir;
                    opt.InstallPawnIo = installPawnIo;
                    opt.CreateDesktopShortcut = createDesktop;
                    opt.CreateStartMenuShortcut = createStartMenu;
                    opt.EnableAutoStart = autoStart;
                    opt.LaunchAfterInstall = launchAfter;
                    InstallerEngine.RunInstall(opt, null);
                    return 0;
                }
                catch (Exception ex)
                {
                    try { Console.Error.WriteLine("Install failed: " + ex.Message); } catch { }
                    return 1;
                }
            }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            SetupWindow win = new SetupWindow(defaultDir, !string.IsNullOrEmpty(DetectExistingInstallDir()));
            app.Run(win);
            return 0;
        }

        public static string DetectExistingInstallDir()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(UninstallRegPath, false))
                {
                    if (key != null)
                    {
                        object loc = key.GetValue("InstallLocation");
                        if (loc != null)
                        {
                            string s = loc.ToString().Trim();
                            if (!string.IsNullOrEmpty(s)) return s;
                        }
                    }
                }
            }
            catch { }
            return null;
        }
    }

    public class InstallOptions
    {
        public string InstallDir;
        public bool InstallPawnIo;
        public bool CreateDesktopShortcut;
        public bool CreateStartMenuShortcut;
        public bool EnableAutoStart;
        public bool LaunchAfterInstall;
    }

    public delegate void ProgressCallback(int percent, string message);

    public static class InstallerEngine
    {
        public static bool IsPawnIoInstalled()
        {
            try
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (File.Exists(System.IO.Path.Combine(pf, "PawnIO", "PawnIOLib.dll"))) return true;
                string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                if (!string.IsNullOrEmpty(pf86) && File.Exists(System.IO.Path.Combine(pf86, "PawnIO", "PawnIOLib.dll"))) return true;
            }
            catch { }
            return RunCommandHidden("sc.exe", "query PawnIO", 4000) == 0;
        }

        public static string RunInstall(InstallOptions opt, ProgressCallback report)
        {
            List<string> warnings = new List<string>();
            Action<int, string> emit = delegate(int p, string m)
            {
                if (report != null) report(p, m);
            };

            string installDir = opt.InstallDir.Trim().TrimEnd('\\', '/');
            if (string.IsNullOrEmpty(installDir))
                throw new InvalidOperationException("安装目录不能为空。");

            emit(5, "正在检查并关闭运行中的 FocusBlock...");
            StopRunningFocusBlock();

            emit(15, "正在准备安装目录: " + installDir);
            Directory.CreateDirectory(installDir);

            string tempPawnSetup = null;
            long totalBytes = 0;

            emit(25, "正在解压程序主文件与硬件监测运行库...");
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream resStream = asm.GetManifestResourceStream(Program.PayloadResourceName))
            {
                if (resStream == null)
                    throw new InvalidOperationException("安装包内嵌数据损坏（未找到 payload.zip）。");

                using (ZipArchive archive = new ZipArchive(resStream, ZipArchiveMode.Read))
                {
                    int totalEntries = archive.Entries.Count;
                    int idx = 0;
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        idx++;
                        string norm = entry.FullName.Replace('/', '\\').TrimStart('\\');
                        if (string.IsNullOrEmpty(norm) || norm.EndsWith("\\")) continue;

                        if (norm.StartsWith("deps\\", StringComparison.OrdinalIgnoreCase))
                        {
                            if (norm.EndsWith("PawnIO_setup.exe", StringComparison.OrdinalIgnoreCase) && opt.InstallPawnIo)
                            {
                                tempPawnSetup = System.IO.Path.Combine(
                                    System.IO.Path.GetTempPath(),
                                    "PawnIO_setup_" + Guid.NewGuid().ToString("N") + ".exe");
                                ExtractEntryOverwrite(entry, tempPawnSetup);
                            }
                            continue;
                        }

                        string destPath = System.IO.Path.Combine(installDir, norm);
                        string destFolder = System.IO.Path.GetDirectoryName(destPath);
                        if (!string.IsNullOrEmpty(destFolder)) Directory.CreateDirectory(destFolder);

                        // Preserve user's existing focusblock.ini on upgrade
                        if (string.Equals(norm, "focusblock.ini", StringComparison.OrdinalIgnoreCase) && File.Exists(destPath))
                            continue;

                        ExtractEntryOverwrite(entry, destPath);
                        totalBytes += entry.Length;

                        int pct = 25 + (int)(30.0 * idx / Math.Max(1, totalEntries));
                        emit(pct, "正在写入: " + norm);
                    }
                }
            }

            if (opt.InstallPawnIo)
            {
                if (IsPawnIoInstalled())
                {
                    emit(68, "检测到系统已安装 PawnIO 驱动，自动跳过。");
                }
                else if (!string.IsNullOrEmpty(tempPawnSetup) && File.Exists(tempPawnSetup))
                {
                    emit(62, "正在静默安装 PawnIO 硬件传感器驱动（约 5-15 秒）...");
                    int rc = RunCommandHidden(tempPawnSetup, "-install -silent", 90000);
                    if (rc == 0 || IsPawnIoInstalled())
                    {
                        emit(75, "PawnIO 硬件传感器驱动安装成功。");
                    }
                    else
                    {
                        string w = "PawnIO 驱动静默安装返回代码 " + rc + "，如无法读取 CPU 温度请手动安装 PawnIO。";
                        warnings.Add(w);
                        emit(75, w);
                    }
                }
            }
            else
            {
                emit(72, "已跳过 PawnIO 驱动安装。");
            }

            if (!string.IsNullOrEmpty(tempPawnSetup))
            {
                try { File.Delete(tempPawnSetup); } catch { }
            }

            string exePath = System.IO.Path.Combine(installDir, "FocusBlock.exe");
            string uninstPath = System.IO.Path.Combine(installDir, "Uninstall.exe");

            emit(80, "正在创建快捷方式...");
            if (opt.CreateDesktopShortcut)
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(
                    System.IO.Path.Combine(desktop, "FocusBlock.lnk"),
                    exePath,
                    installDir,
                    "FocusBlock 桌面番茄与硬件监控");
            }
            if (opt.CreateStartMenuShortcut)
            {
                string startPrograms = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
                string groupDir = System.IO.Path.Combine(startPrograms, "FocusBlock");
                Directory.CreateDirectory(groupDir);
                CreateShortcut(
                    System.IO.Path.Combine(groupDir, "FocusBlock.lnk"),
                    exePath,
                    installDir,
                    "FocusBlock 桌面番茄与硬件监控");
                CreateShortcut(
                    System.IO.Path.Combine(groupDir, "卸载 FocusBlock.lnk"),
                    uninstPath,
                    installDir,
                    "卸载 FocusBlock");
            }

            emit(88, "正在写入 Windows 应用卸载注册信息...");
            RegisterUninstallEntry(installDir, exePath, uninstPath, totalBytes);

            if (opt.EnableAutoStart)
            {
                emit(93, "正在配置管理员免 UAC 开机自启任务...");
                if (!CreateElevatedAutoStartTask(exePath))
                {
                    warnings.Add("开机自启计划任务创建失败，可在程序内设置中重新勾选。");
                }
                else
                {
                    RemoveHkcuRunEntry();
                }
            }

            if (opt.LaunchAfterInstall && File.Exists(exePath))
            {
                emit(97, "正在启动 FocusBlock...");
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = exePath;
                    psi.WorkingDirectory = installDir;
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                }
                catch (Exception ex)
                {
                    warnings.Add("自动启动失败：" + ex.Message);
                }
            }

            emit(100, "安装完成！");
            return warnings.Count > 0 ? string.Join("\n", warnings.ToArray()) : "";
        }

        private static void ExtractEntryOverwrite(ZipArchiveEntry entry, string destPath)
        {
            using (Stream src = entry.Open())
            using (FileStream dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.CopyTo(dst);
            }
        }

        private static void StopRunningFocusBlock()
        {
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
                Thread.Sleep(300);
            }
            catch { }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workingDir, string description)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            try
            {
                object shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { lnkPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); } catch { }
            }
        }

        private static void RegisterUninstallEntry(string installDir, string exePath, string uninstPath, long totalBytes)
        {
            using (RegistryKey key = Registry.LocalMachine.CreateSubKey(Program.UninstallRegPath))
            {
                if (key == null) return;
                key.SetValue("DisplayName", Program.DisplayName, RegistryValueKind.String);
                key.SetValue("DisplayVersion", Program.AppVersion, RegistryValueKind.String);
                key.SetValue("Publisher", "FocusBlock", RegistryValueKind.String);
                key.SetValue("DisplayIcon", exePath + ",0", RegistryValueKind.String);
                key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
                key.SetValue("UninstallString", "\"" + uninstPath + "\"", RegistryValueKind.String);
                key.SetValue("QuietUninstallString", "\"" + uninstPath + "\" /S", RegistryValueKind.String);
                key.SetValue("EstimatedSize", (int)Math.Max(1, totalBytes / 1024), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        private static string XmlEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
        }

        private static bool CreateElevatedAutoStartTask(string exePath)
        {
            string xmlPath = null;
            try
            {
                string workDir = System.IO.Path.GetDirectoryName(exePath) ?? "";
                string userId = Environment.UserDomainName + "\\" + Environment.UserName;
                string xml =
                    "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                    "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                    "  <RegistrationInfo><Description>FocusBlock Desktop Widget Elevated AutoStart</Description></RegistrationInfo>\r\n" +
                    "  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + XmlEscape(userId) + "</UserId></LogonTrigger></Triggers>\r\n" +
                    "  <Principals><Principal id=\"Author\"><UserId>" + XmlEscape(userId) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
                    "  <Settings>\r\n" +
                    "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                    "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                    "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                    "    <AllowHardTerminate>false</AllowHardTerminate>\r\n" +
                    "    <StartWhenAvailable>true</StartWhenAvailable>\r\n" +
                    "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
                    "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
                    "    <Enabled>true</Enabled>\r\n" +
                    "    <Hidden>false</Hidden>\r\n" +
                    "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                    "    <Priority>7</Priority>\r\n" +
                    "  </Settings>\r\n" +
                    "  <Actions Context=\"Author\"><Exec><Command>" + XmlEscape(exePath) + "</Command><WorkingDirectory>" + XmlEscape(workDir) + "</WorkingDirectory></Exec></Actions>\r\n" +
                    "</Task>";
                xmlPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "focusblock_task_" + Guid.NewGuid().ToString("N") + ".xml");
                File.WriteAllText(xmlPath, xml, Encoding.Unicode);
                return RunCommandHidden("schtasks.exe", "/Create /TN \"FocusBlock_AutoStart\" /XML \"" + xmlPath + "\" /F", 8000) == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (!string.IsNullOrEmpty(xmlPath))
                {
                    try { File.Delete(xmlPath); } catch { }
                }
            }
        }

        private static void RemoveHkcuRunEntry()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key != null && key.GetValue("FocusBlock") != null)
                        key.DeleteValue("FocusBlock", false);
                }
            }
            catch { }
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
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        return -2;
                    }
                    return p.ExitCode;
                }
            }
            catch
            {
                return -1;
            }
        }
    }

    public class SetupWindow : Window
    {
        private TextBox _txtPath;
        private Button _btnBrowse;
        private CheckBox _chkPawnIo;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkAutoStart;
        private CheckBox _chkLaunch;
        private ProgressBar _progress;
        private TextBlock _lblStatus;
        private Button _btnInstall;
        private Button _btnCancel;
        private bool _installing;
        private bool _finished;

        public SetupWindow(string defaultDir, bool isUpgrade)
        {
            Title = "FocusBlock 安装向导 v" + Program.AppVersion;
            Width = 540;
            Height = 470;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));

            bool pawnAlready = InstallerEngine.IsPawnIoInstalled();

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Header banner
            Border header = new Border
            {
                Padding = new Thickness(24, 20, 24, 18),
                Background = new LinearGradientBrush(
                    Color.FromRgb(30, 41, 59),
                    Color.FromRgb(15, 23, 42),
                    new Point(0, 0),
                    new Point(1, 1)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 148, 163, 184)),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            DockPanel headerDock = new DockPanel();
            headerDock.Children.Add(BuildMiniLogo());

            StackPanel titleStack = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = Program.DisplayName,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = "v" + Program.AppVersion + "  ·  零后台进程 · CPU/GPU 硬件监控 · 番茄专注",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                Margin = new Thickness(0, 4, 0, 0)
            });
            headerDock.Children.Add(titleStack);
            header.Child = headerDock;
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // Body
            StackPanel body = new StackPanel { Margin = new Thickness(24, 18, 24, 12) };

            body.Children.Add(new TextBlock
            {
                Text = "安装目录",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                Margin = new Thickness(0, 0, 0, 6)
            });

            Grid pathGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            pathGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pathGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _txtPath = new TextBox
            {
                Text = defaultDir,
                Height = 32,
                Padding = new Thickness(8, 5, 8, 5),
                FontSize = 12.5,
                Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                BorderThickness = new Thickness(1),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_txtPath, 0);
            pathGrid.Children.Add(_txtPath);

            _btnBrowse = new Button
            {
                Content = "浏览...",
                Width = 76,
                Height = 32,
                Margin = new Thickness(8, 0, 0, 0),
                Background = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            _btnBrowse.Click += OnBrowseClick;
            Grid.SetColumn(_btnBrowse, 1);
            pathGrid.Children.Add(_btnBrowse);
            body.Children.Add(pathGrid);

            string pawnLabel = pawnAlready
                ? "检测硬件驱动 PawnIO（本机已安装，将自动跳过）"
                : "自动安装 PawnIO 2.2.0 硬件传感器驱动（读取 CPU 温度/功耗/风扇必备）";

            _chkPawnIo = MakeCheck(pawnLabel, true);
            _chkDesktop = MakeCheck("创建桌面快捷方式", true);
            _chkStartMenu = MakeCheck("创建开始菜单快捷方式与卸载入口", true);
            _chkAutoStart = MakeCheck("开机自动启动（管理员免 UAC 静默自启）", true);
            _chkLaunch = MakeCheck("安装完成后立即启动 FocusBlock", true);

            body.Children.Add(_chkPawnIo);
            body.Children.Add(_chkDesktop);
            body.Children.Add(_chkStartMenu);
            body.Children.Add(_chkAutoStart);
            body.Children.Add(_chkLaunch);

            _progress = new ProgressBar
            {
                Height = 8,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Margin = new Thickness(0, 14, 0, 6),
                Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(0)
            };
            body.Children.Add(_progress);

            _lblStatus = new TextBlock
            {
                Text = isUpgrade ? "检测到已有安装，将保留现有配置并升级覆盖。" : "准备就绪，所有依赖已内置，点击按钮即可一键安装。",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            body.Children.Add(_lblStatus);

            Grid.SetRow(body, 1);
            root.Children.Add(body);

            // Footer buttons
            Border footer = new Border
            {
                Padding = new Thickness(24, 14, 24, 18),
                Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(45, 148, 163, 184)),
                BorderThickness = new Thickness(0, 1, 0, 0)
            };
            DockPanel footDock = new DockPanel();

            TextBlock footHint = new TextBlock
            {
                Text = "已内嵌 LibreHardwareMonitorLib 0.9.6 + PawnIO 2.2.0",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(footHint, Dock.Left);
            footDock.Children.Add(footHint);

            StackPanel btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _btnCancel = new Button
            {
                Content = "取消",
                Width = 84,
                Height = 34,
                Margin = new Thickness(0, 0, 10, 0),
                Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            _btnCancel.Click += delegate { if (!_installing) Close(); };

            _btnInstall = new Button
            {
                Content = isUpgrade ? "立即升级" : "立即安装",
                Width = 110,
                Height = 34,
                FontWeight = FontWeights.Bold,
                Background = new SolidColorBrush(Color.FromRgb(14, 165, 233)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            _btnInstall.Click += OnInstallClick;

            btnRow.Children.Add(_btnCancel);
            btnRow.Children.Add(_btnInstall);
            footDock.Children.Add(btnRow);
            footer.Child = footDock;
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;
        }

        private static Border BuildMiniLogo()
        {
            Border b = new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(110, 148, 163, 184)),
                BorderThickness = new Thickness(1.2)
            };
            Canvas c = new Canvas { Width = 44, Height = 44 };
            Polyline wave = new Polyline
            {
                Stroke = new SolidColorBrush(Color.FromRgb(245, 196, 81)),
                StrokeThickness = 2.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Points = new PointCollection(new Point[]
                {
                    new Point(8, 18), new Point(15, 18), new Point(19, 10),
                    new Point(24, 21), new Point(29, 14), new Point(35, 14)
                })
            };
            Line bar1 = new Line
            {
                X1 = 9, Y1 = 27, X2 = 34, Y2 = 27,
                Stroke = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                StrokeThickness = 3.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            Line bar2 = new Line
            {
                X1 = 9, Y1 = 34, X2 = 25, Y2 = 34,
                Stroke = new SolidColorBrush(Color.FromRgb(251, 113, 133)),
                StrokeThickness = 3.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            c.Children.Add(wave);
            c.Children.Add(bar1);
            c.Children.Add(bar2);
            b.Child = c;
            return b;
        }

        private static CheckBox MakeCheck(string text, bool isChecked)
        {
            return new CheckBox
            {
                Content = text,
                IsChecked = isChecked,
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                FontSize = 12.5,
                Margin = new Thickness(0, 4, 0, 4)
            };
        }

        private void OnBrowseClick(object sender, RoutedEventArgs e)
        {
            using (System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "请选择 FocusBlock 的安装目录";
                dlg.SelectedPath = _txtPath.Text;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                {
                    string picked = dlg.SelectedPath.TrimEnd('\\');
                    if (!picked.EndsWith("\\FocusBlock", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(System.IO.Path.GetFileName(picked), "FocusBlock", StringComparison.OrdinalIgnoreCase))
                    {
                        picked = System.IO.Path.Combine(picked, "FocusBlock");
                    }
                    _txtPath.Text = picked;
                }
            }
        }

        private void OnInstallClick(object sender, RoutedEventArgs e)
        {
            if (_finished)
            {
                Close();
                return;
            }
            if (_installing) return;

            InstallOptions opt = new InstallOptions();
            opt.InstallDir = _txtPath.Text;
            opt.InstallPawnIo = _chkPawnIo.IsChecked == true;
            opt.CreateDesktopShortcut = _chkDesktop.IsChecked == true;
            opt.CreateStartMenuShortcut = _chkStartMenu.IsChecked == true;
            opt.EnableAutoStart = _chkAutoStart.IsChecked == true;
            opt.LaunchAfterInstall = _chkLaunch.IsChecked == true;

            _installing = true;
            SetControlsEnabled(false);
            _btnInstall.Content = "安装中...";

            Thread worker = new Thread(delegate()
            {
                try
                {
                    string warnings = InstallerEngine.RunInstall(opt, delegate(int pct, string msg)
                    {
                        Dispatcher.BeginInvoke((Action)delegate()
                        {
                            _progress.Value = pct;
                            _lblStatus.Text = msg;
                        });
                    });

                    Dispatcher.BeginInvoke((Action)delegate()
                    {
                        _installing = false;
                        _finished = true;
                        _progress.Value = 100;
                        _progress.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                        _btnInstall.IsEnabled = true;
                        _btnInstall.Content = "完成";
                        _btnInstall.Background = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                        _btnCancel.Visibility = Visibility.Collapsed;
                        if (!string.IsNullOrEmpty(warnings))
                        {
                            _lblStatus.Text = "安装已完成（存在提示，请查看弹窗）。";
                            MessageBox.Show(this, "FocusBlock 安装完成，但有以下提示：\n\n" + warnings, "安装完成", MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                        else
                        {
                            _lblStatus.Text = "FocusBlock 已安装完成！可在桌面或开始菜单随时启动。";
                        }
                    });
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke((Action)delegate()
                    {
                        _installing = false;
                        SetControlsEnabled(true);
                        _btnInstall.Content = "重试安装";
                        _lblStatus.Text = "安装失败：" + ex.Message;
                        MessageBox.Show(this, "安装过程中发生错误：\n" + ex.Message, "安装失败", MessageBoxButton.OK, MessageBoxImage.Error);
                    });
                }
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void SetControlsEnabled(bool enabled)
        {
            _txtPath.IsEnabled = enabled;
            _btnBrowse.IsEnabled = enabled;
            _chkPawnIo.IsEnabled = enabled;
            _chkDesktop.IsEnabled = enabled;
            _chkStartMenu.IsEnabled = enabled;
            _chkAutoStart.IsEnabled = enabled;
            _chkLaunch.IsEnabled = enabled;
            _btnInstall.IsEnabled = enabled;
            _btnCancel.IsEnabled = enabled;
        }
    }
}
