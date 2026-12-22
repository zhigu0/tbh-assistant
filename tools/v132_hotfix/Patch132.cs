using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

internal enum TargetState
{
    Missing,
    WrongName,
    OfficialOld,
    AlreadyFixed,
    Unknown
}

internal static class PatchEngine
{
    public const string TargetName = "TBH助手132.exe";
    public const string OldSha256 = "D0FC3A83372B832DA65282578D61CEA38A28B799417FB4B9C7E87E12136FC76C";
    private const string ResourceName = "FixedApp.exe";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{BC1D7C76-4E16-4006-A2EB-30F1476D04F7}_is1";

    private static byte[] _fixedBytes;
    private static string _fixedSha256;

    private static void EnsureFixed()
    {
        if (_fixedBytes != null) return;
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
        {
            if (s == null) throw new InvalidOperationException("补丁文件损坏：缺少修复后的主程序资源。");
            using (MemoryStream ms = new MemoryStream())
            {
                s.CopyTo(ms);
                _fixedBytes = ms.ToArray();
            }
        }
        _fixedSha256 = Sha256Hex(_fixedBytes);
    }

    private static string Sha256Hex(byte[] data)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(data);
            StringBuilder sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("X2"));
            return sb.ToString();
        }
    }

    public static string Sha256File(string path)
    {
        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(fs);
            StringBuilder sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("X2"));
            return sb.ToString();
        }
    }

    public static TargetState GetState(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return TargetState.Missing;
        string full;
        try { full = Path.GetFullPath(target.Trim().Trim('"')); }
        catch { return TargetState.Missing; }
        if (!File.Exists(full)) return TargetState.Missing;
        if (!string.Equals(Path.GetFileName(full), TargetName, StringComparison.OrdinalIgnoreCase)) return TargetState.WrongName;
        EnsureFixed();
        string hash = Sha256File(full);
        if (string.Equals(hash, _fixedSha256, StringComparison.OrdinalIgnoreCase)) return TargetState.AlreadyFixed;
        if (string.Equals(hash, OldSha256, StringComparison.OrdinalIgnoreCase)) return TargetState.OfficialOld;
        return TargetState.Unknown;
    }

    public static string Apply(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException("请先选择 TBH助手132.exe 主程序。");
        string path = target.Trim().Trim('"');
        string full;
        try { full = Path.GetFullPath(path); }
        catch { throw new ArgumentException("主程序路径无效。"); }
        if (!File.Exists(full)) throw new FileNotFoundException("找不到主程序：" + full);
        if (!string.Equals(Path.GetFileName(full), TargetName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请选择 TBH助手132.exe，而不是其他文件。");
        EnsureFixed();
        string current = Sha256File(full);
        if (string.Equals(current, _fixedSha256, StringComparison.OrdinalIgnoreCase))
            return "已经安装过本修复补丁，无需重复修复。";
        if (!string.Equals(current, OldSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("所选文件不是官方 v132 主程序（文件校验不一致），为避免破坏程序，已取消修复。");

#if !PATCHTEST
        string processName = Path.GetFileNameWithoutExtension(full);
        Process[] running = Process.GetProcessesByName(processName);
        if (running.Length > 0)
            throw new InvalidOperationException("检测到 TBH 助手正在运行。请先关闭助手窗口，再点击“一键修复”。");
#endif

        string dir = Path.GetDirectoryName(full);
        string backup = Path.Combine(dir, TargetName + ".v132bak");
        string temp = Path.Combine(dir, TargetName + ".new");
        try
        {
            File.Copy(full, backup, true);
            File.WriteAllBytes(temp, _fixedBytes);
            if (!string.Equals(Sha256File(temp), _fixedSha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("生成临时主程序失败（校验不一致）。");
            File.Copy(temp, full, true);
            if (!string.Equals(Sha256File(full), _fixedSha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(backup, full, true);
                throw new IOException("替换后的主程序校验失败，已自动恢复旧主程序。");
            }
            return "修复完成。\r\n\r\n旧主程序已备份为：\r\n" + backup
                + "\r\n\r\n请关闭本窗口，然后正常启动 TBH 助手。\r\n配置、方案、日志和模板图片均未改动。";
        }
        catch (UnauthorizedAccessException)
        {
            throw new UnauthorizedAccessException("没有权限修改该文件夹。请确认助手已关闭，并尝试右键本补丁“以管理员身份运行”。");
        }
        catch (IOException ex)
        {
            throw new IOException("替换主程序失败：" + ex.Message + "\r\n请确认 TBH 助手已经关闭，然后重试。", ex);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    private static void AddIfFile(List<string> list, string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path)) return;
            string full = Path.GetFullPath(path.Trim().Trim('"'));
            if (File.Exists(full)) list.Add(full);
        }
        catch { }
    }

    private static void AddRegistryInstallLocations(List<string> list)
    {
        RegistryHive[] hives = new RegistryHive[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine };
        RegistryView[] views = new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 };
        foreach (RegistryHive hive in hives)
        {
            foreach (RegistryView view in views)
            {
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                    using (RegistryKey key = baseKey.OpenSubKey(UninstallKey))
                    {
                        if (key == null) continue;
                        string[] valueNames = new string[] { "InstallLocation", "Inno Setup: App Path" };
                        foreach (string valueName in valueNames)
                        {
                            string loc = key.GetValue(valueName) as string;
                            if (!string.IsNullOrWhiteSpace(loc))
                                AddIfFile(list, Path.Combine(loc.Trim().Trim('"'), TargetName));
                        }
                    }
                }
                catch { }
            }
        }
    }

    public static string AutoDetect()
    {
        List<string> candidates = new List<string>();
        AddIfFile(candidates, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, TargetName));
        string env = Environment.GetEnvironmentVariable("TBH_ASSISTANT_DIR");
        if (!string.IsNullOrWhiteSpace(env)) AddIfFile(candidates, Path.Combine(env, TargetName));
        AddRegistryInstallLocations(candidates);
        AddIfFile(candidates, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "TBH助手132", TargetName));
        AddIfFile(candidates, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "TBH助手", TargetName));
        AddIfFile(candidates, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "TBH助手132", TargetName));
        AddIfFile(candidates, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "TBH助手132", TargetName));
        AddIfFile(candidates, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "TBH助手132", TargetName));
        return candidates.Count > 0 ? candidates[0] : "";
    }
}

internal sealed class PatchForm : Form
{
    private readonly TextBox _target = new TextBox();
    private readonly Button _browse = new Button();
    private readonly Button _patch = new Button();
    private readonly Button _close = new Button();
    private readonly Label _status = new Label();

    public PatchForm(string[] args)
    {
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        Text = "TBH 游戏助手 - 公文包识别修复补丁";
        ClientSize = new Size(610, 292);
        MinimumSize = new Size(626, 331);
        MaximumSize = new Size(626, 331);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        AcceptButton = _patch;
        CancelButton = _close;

        Label title = new Label();
        title.Text = "公文包识别修复补丁";
        title.Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold, GraphicsUnit.Point);
        title.AutoSize = true;
        title.Location = new Point(24, 18);
        Controls.Add(title);

        Label desc = new Label();
        desc.Text = "修复内容：腐蚀、炼金术、制作模式的公文包识别。\r\n"
            + "本补丁只替换主程序 TBH助手132.exe，不修改配置、方案、日志和模板图片。\r\n"
            + "请先关闭正在运行的 TBH 助手，再点击“一键修复”。";
        desc.AutoSize = false;
        desc.Location = new Point(24, 58);
        desc.Size = new Size(562, 76);
        Controls.Add(desc);

        Label pathLabel = new Label();
        pathLabel.Text = "主程序：";
        pathLabel.AutoSize = true;
        pathLabel.Location = new Point(24, 146);
        Controls.Add(pathLabel);

        _target.Location = new Point(88, 142);
        _target.Size = new Size(402, 25);
        _target.TextChanged += delegate { UpdateStatus(); };
        Controls.Add(_target);

        _browse.Text = "浏览...";
        _browse.Location = new Point(497, 140);
        _browse.Size = new Size(88, 29);
        _browse.Click += delegate { Browse(); };
        Controls.Add(_browse);

        _status.Location = new Point(24, 184);
        _status.Size = new Size(562, 48);
        _status.ForeColor = Color.DimGray;
        Controls.Add(_status);

        _patch.Text = "一键修复";
        _patch.Location = new Point(388, 240);
        _patch.Size = new Size(102, 32);
        _patch.Click += delegate { Patch(); };
        Controls.Add(_patch);

        _close.Text = "关闭";
        _close.Location = new Point(497, 240);
        _close.Size = new Size(88, 32);
        _close.Click += delegate { Close(); };
        Controls.Add(_close);

        string initial = null;
        if (args != null && args.Length > 0 && !args[0].StartsWith("/"))
            initial = args[0];
        if (!string.IsNullOrWhiteSpace(initial))
        {
            try
            {
                if (Directory.Exists(initial)) initial = Path.Combine(initial, PatchEngine.TargetName);
                _target.Text = initial;
            }
            catch { }
        }
        if (string.IsNullOrWhiteSpace(_target.Text))
            _target.Text = PatchEngine.AutoDetect();
        UpdateStatus();
    }

    private void Browse()
    {
        using (OpenFileDialog dlg = new OpenFileDialog())
        {
            dlg.Title = "选择 TBH助手132.exe";
            dlg.Filter = "TBH助手132 主程序 (TBH助手132.exe)|TBH助手132.exe|可执行文件 (*.exe)|*.exe";
            dlg.CheckFileExists = true;
            dlg.Multiselect = false;
            if (!string.IsNullOrWhiteSpace(_target.Text))
            {
                try
                {
                    string dir = Path.GetDirectoryName(_target.Text.Trim().Trim('"'));
                    if (Directory.Exists(dir)) dlg.InitialDirectory = dir;
                }
                catch { }
            }
            if (dlg.ShowDialog(this) == DialogResult.OK) _target.Text = dlg.FileName;
        }
    }

    private void UpdateStatus()
    {
        TargetState st = PatchEngine.GetState(_target.Text);
        if (st == TargetState.OfficialOld) { _status.ForeColor = Color.DarkGreen; _status.Text = "已找到官方 v132 主程序，可以重新应用修复。"; }
        else if (st == TargetState.AlreadyFixed) { _status.ForeColor = Color.DarkGreen; _status.Text = "该主程序已经是修复版，无需重复修复。"; }
        else if (st == TargetState.WrongName) { _status.ForeColor = Color.DarkRed; _status.Text = "请选择 TBH助手132.exe 主程序文件。"; }
        else if (st == TargetState.Unknown) { _status.ForeColor = Color.DarkRed; _status.Text = "所选文件不是官方 v132 主程序，补丁不会修改它。"; }
        else { _status.ForeColor = Color.DimGray; _status.Text = "未自动找到主程序。请点击“浏览...”选择 TBH助手132.exe。"; }
    }

    private void Patch()
    {
        try
        {
            string msg = PatchEngine.Apply(_target.Text);
            UpdateStatus();
            MessageBox.Show(this, msg, "公文包识别修复补丁", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            UpdateStatus();
            MessageBox.Show(this, ex.Message, "公文包识别修复补丁", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 2 && string.Equals(args[0], "/apply", StringComparison.OrdinalIgnoreCase))
        {
            string logPath = null;
            for (int i = 2; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], "/log", StringComparison.OrdinalIgnoreCase)) logPath = args[i + 1];
            }
            string msg;
            int code;
            try { msg = PatchEngine.Apply(args[1]); code = 0; }
            catch (Exception ex) { msg = ex.Message; code = 2; }
            if (!string.IsNullOrWhiteSpace(logPath))
            {
                try { File.WriteAllText(logPath, msg, new UTF8Encoding(false)); } catch { }
            }
            return code;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new PatchForm(args));
        return 0;
    }
}
