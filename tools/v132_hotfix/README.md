# v132 公文包识别修复补丁工具

`Patch132.cs` 是 v132 公文包识别修复补丁程序的源码。补丁程序会：

- 自动查找或让用户选择 `TBH助手132.exe`；
- 校验所选文件是否为官方 v132 旧主程序；
- 备份旧文件为 `TBH助手132.exe.v132bak`，再替换为修复后的主程序；
- 不改动配置、方案、日志和模板。

编译时需要把修复后的 `TBH助手132.exe` 作为名为 `FixedApp.exe` 的资源嵌入，目标为 .NET Framework 4.x WinForms 程序，例如：

```powershell
csc /target:winexe /codepage:65001 /out:TBH132_briefcase_hotfix.exe `
  /resource:TBH助手132.exe,FixedApp.exe `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  Patch132.cs
```

修复后的主程序由本仓库 `src/Processor.cs` 中的公文包搜索修复编译得到。
