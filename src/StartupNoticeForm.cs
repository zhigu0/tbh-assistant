using System;
using System.Drawing;
using System.Windows.Forms;

// 启动使用须知：在 MainForm 创建之前显示，用户点“同意并继续”后才加载/进入主程序。
// 因此贸易船自动恢复、主循环等自动操作不会在弹窗期间启动；关闭窗口等同“退出”。
internal sealed class StartupNoticeForm : Form
{
    public StartupNoticeForm()
    {
        Text = "TBH 游戏助手 - 使用须知";
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.F(9.5f, FontStyle.Regular);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        TopMost = true;

        const int width = 720;
        const int pad = 30;
        int content = width - pad * 2;

        Label title = UiUtil.Label("使用须知", 14f, Theme.Gold, FontStyle.Bold);
        title.Location = new Point(pad, 22);
        Controls.Add(title);
        int y = 22 + title.PreferredSize.Height + 16;

        Label lead = UiUtil.Label("本软件不得用于商业用途，仅做学习交流使用。", 10.5f, Theme.Gold, FontStyle.Bold);
        lead.MaximumSize = new Size(content, 0);
        lead.Location = new Point(pad, y);
        Controls.Add(lead);
        y += lead.PreferredSize.Height + 16;

        Label body = UiUtil.Label(
            "包括但不限于出售、付费分发、代练代打、外挂牟利等商业用途。\r\n\r\n" +
            "本软件与游戏官方及任何第三方平台无关，仅通过屏幕识别和模拟键鼠操作，不修改游戏文件、存档或内存。\r\n\r\n" +
            "使用本软件可能违反游戏服务条款并导致账号受限或封禁，使用风险由使用者自行承担。",
            9.5f, Theme.Text, FontStyle.Regular);
        body.MaximumSize = new Size(content, 0);
        body.Location = new Point(pad, y);
        Controls.Add(body);
        y += body.PreferredSize.Height + 20;

        Label tip = UiUtil.Label("点击“同意并继续”即表示您已阅读并同意上述说明；点击“退出”将关闭本软件。", 8.5f, Theme.Sub, FontStyle.Regular);
        tip.MaximumSize = new Size(content, 0);
        tip.Location = new Point(pad, y);
        Controls.Add(tip);
        y += tip.PreferredSize.Height + 24;

        GoldBtn exitBtn = new GoldBtn();
        exitBtn.Text = "退出";
        exitBtn.Size = new Size(110, 38);
        exitBtn.DialogResult = DialogResult.Cancel;
        Controls.Add(exitBtn);

        GoldBtn agreeBtn = new GoldBtn();
        agreeBtn.Text = "同意并继续";
        agreeBtn.Size = new Size(170, 38);
        agreeBtn.Toggled = true;
        agreeBtn.DialogResult = DialogResult.OK;
        Controls.Add(agreeBtn);

        agreeBtn.Location = new Point(width - pad - agreeBtn.Width, y);
        exitBtn.Location = new Point(agreeBtn.Left - 12 - exitBtn.Width, y);

        ClientSize = new Size(width, y + agreeBtn.Height + 26);
        AcceptButton = agreeBtn;
        CancelButton = exitBtn;
        ActiveControl = agreeBtn;

        FormClosing += delegate
        {
            if (DialogResult == DialogResult.None) DialogResult = DialogResult.Cancel;
        };
    }
}
