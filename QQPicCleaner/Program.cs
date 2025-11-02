using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;

static class Program
{
    // 导入Windows API用于隐藏控制台窗口
    [DllImport("kernel32.dll")]
    static extern IntPtr GetConsoleWindow();

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    const int SW_HIDE = 0; // 隐藏窗口

    [STAThread]
    static void Main()
    {
        // 临时显示控制台窗口用于输入
        AllocConsole(); // 创建控制台窗口

        // 控制台输入QQ号
        string qqNumber = GetQQNumberFromConsole();

        // 输入完成后隐藏控制台窗口
        IntPtr consoleHandle = GetConsoleWindow();
        ShowWindow(consoleHandle, SW_HIDE);

        // 启动后台服务（托盘图标）
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new CleanerApplicationContext(qqNumber));
    }

    // 控制台输入QQ号
    private static string GetQQNumberFromConsole()
    {
        Console.WriteLine("QQ图片缓存清理工具");
        Console.Write("请输入QQ号码：");
        string qq = Console.ReadLine()?.Trim();

        while (string.IsNullOrWhiteSpace(qq))
        {
            Console.Write("QQ号码不能为空，请重新输入：");
            qq = Console.ReadLine()?.Trim();
        }
        return qq;
    }

    // 临时创建控制台窗口（用于WinExe类型程序）
    [DllImport("kernel32.dll")]
    static extern bool AllocConsole();
}

public class CleanerApplicationContext : ApplicationContext
{
    private string targetPath1;
    private string targetPath2;
    private string targetPath3;
    private NotifyIcon trayIcon;
    private Thread monitorThread;
    private bool isMonitoring = false;

    // 接收控制台输入的QQ号
    public CleanerApplicationContext(string qqNumber)
    {
        // 初始化路径
        targetPath1 = $"D:\\qq2\\{qqNumber}\\nt_qq\\nt_data\\Pic";
        targetPath2 = $"D:\\qq2\\{qqNumber}\\nt_qq\\nt_data\\Emoji\\emoji-related\\emoji";
        targetPath3 = $"D:\\qq2\\{qqNumber}\\nt_qq\\nt_data\\Emoji\\emoji-recv";


        // 验证路径
        if (!IsPathsValid())
        {
            MessageBox.Show($"路径不存在：\n{targetPath1}\n{targetPath2}\n请检查QQ号码是否正确",
                "路径错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Application.Exit();
            return;
        }

        InitializeTrayIcon();
    }

    private void InitializeTrayIcon()
    {
        trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Shield,
            Text = "QQ图片缓存清理工具",
            Visible = true
        };

        var contextMenu = new ContextMenuStrip();
        contextMenu.Items.Add("单次清理", null, (s, e) => CleanNow());
        contextMenu.Items.Add("开启自动监控", null, (s, e) => StartMonitoring());
        contextMenu.Items.Add("关闭自动监控", null, (s, e) => StopMonitoring());
        contextMenu.Items.Add("退出", null, (s, e) => ExitApplication());

        trayIcon.ContextMenuStrip = contextMenu;
    }

    // 单次清理两个路径
    private void CleanNow()
    {
        if (!IsPathsValid())
        {
            MessageBox.Show("目标路径无效，请先设置正确的QQ号码", "路径错误",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            CleanPath(targetPath1);
            CleanPath(targetPath2);
            ShowBalloonTip("清理完成", "已成功删除所有内容", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            ShowBalloonTip("清理失败", ex.Message, ToolTipIcon.Error);
        }
    }

    // 清理单个路径（核心清理逻辑，时间复杂度 O(n)，n为文件数）
    private void CleanPath(string path)
    {
        // 优先删除文件（延迟加载枚举，减少内存占用）
        foreach (var file in Directory.EnumerateFiles(path))
        {
            File.SetAttributes(file, FileAttributes.Normal); // 移除只读属性
            File.Delete(file);
        }

        // 再删除文件夹（递归删除子目录）
        foreach (var dir in Directory.EnumerateDirectories(path))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private void StartMonitoring()
    {
        if (isMonitoring)
        {
            ShowBalloonTip("提示", "自动监控已在运行", ToolTipIcon.Info);
            return;
        }

        if (!IsPathsValid())
        {
            MessageBox.Show("目标路径无效，请先设置正确的QQ号码", "路径错误",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        isMonitoring = true;
        monitorThread = new Thread(MonitorLoop)
        {
            IsBackground = true,
            Priority = ThreadPriority.Lowest // 最低优先级，不影响系统
        };
        monitorThread.Start();
        ShowBalloonTip("自动监控", "已开启后台监控模式", ToolTipIcon.Info);
    }

    private void StopMonitoring()
    {
        if (!isMonitoring) return;

        isMonitoring = false;
        monitorThread?.Join(1000); // 等待线程结束
        ShowBalloonTip("自动监控", "已关闭后台监控模式", ToolTipIcon.Info);
    }

    // 监控循环（时间复杂度 O(n) 每轮，空间复杂度 O(n) 存储文件列表）
    private void MonitorLoop()
    {
        // 初始清理
        CleanNow();

        // 为两个路径分别创建初始文件列表（哈希集合保证 O(1) 查询）
        var initialFiles1 = new HashSet<string>(Directory.EnumerateFileSystemEntries(targetPath1));
        var initialFiles2 = new HashSet<string>(Directory.EnumerateFileSystemEntries(targetPath2));
        var initialFiles3 = new HashSet<string>(Directory.EnumerateFileSystemEntries(targetPath3));


        while (isMonitoring)
        {
            try
            {
                // 5秒检查一次（降低频率，减少CPU占用）
                Thread.Sleep(5000);

                // 监控第一个路径
                MonitorPath(targetPath1, initialFiles1);
                // 监控第二个路径
                MonitorPath(targetPath2, initialFiles2);
            }
            catch (Exception ex)
            {
                ShowBalloonTip("监控错误", ex.Message, ToolTipIcon.Error);
                Thread.Sleep(5000); // 出错后延迟重试
            }
        }
    }

    // 监控单个路径的新增内容（时间复杂度 O(n)）
    private void MonitorPath(string path, HashSet<string> initialFiles)
    {
        if (!Directory.Exists(path)) return;

        // 延迟加载当前文件列表，减少内存占用
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            if (!initialFiles.Contains(entry)) // O(1) 查询
            {
                // 删除新增内容
                if (File.Exists(entry))
                {
                    File.SetAttributes(entry, FileAttributes.Normal);
                    File.Delete(entry);
                }
                else if (Directory.Exists(entry))
                {
                    Directory.Delete(entry, recursive: true);
                }
                ShowBalloonTip("自动清理", $"已删除新增内容：{Path.GetFileName(entry)}", ToolTipIcon.Info);
            }
        }

        // 更新文件列表（保留现存文件，移除已删除的条目）
        initialFiles.IntersectWith(Directory.EnumerateFileSystemEntries(path));
    }

    // 验证路径有效性
    private bool IsPathsValid()
    {
        return !string.IsNullOrEmpty(targetPath1)
            && !string.IsNullOrEmpty(targetPath2)
            && Directory.Exists(targetPath1)
            && Directory.Exists(targetPath2);
    }

    private void ShowBalloonTip(string title, string message, ToolTipIcon icon)
    {
        trayIcon.ShowBalloonTip(3000, title, message, icon);
    }

    private void ExitApplication()
    {
        StopMonitoring();
        trayIcon.Visible = false;
        Application.Exit();
    }
}
