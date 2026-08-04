# Windows Server 无 Steam 测试指南

## 系统要求

- 使用带“桌面体验”的 Windows Server；Server Core 没有运行 VCL 图形界面所需的交互桌面。
- 优先下载 Win64 程序包。Win32 包用于架构回归，不要求安装 C++Builder。
- Steam 和 Rail Route 均不需要安装。
- 离线中文语音依赖 Windows SAPI 和系统已安装的中文发音人；没有中文发音人时程序会回退，地图与调度功能不受影响。

## 下载和校验

从 fork 仓库的 GitHub Pre-release 下载：

- `ChineseRailOS-0.1.0-alpha.2-Win64.zip`；
- `ChineseRailOS-0.1.0-alpha.2-Win32.zip`（可选）；
- `ChineseRailOS-0.1.0-alpha.2-TestMaps.zip`；
- `ChineseRailOS-RailRouteConverter-0.1.0-alpha.2-win-x64.zip`（复测转换器时使用）；
- Release 附带的资产校验清单。

在 PowerShell 中核对下载文件：

```powershell
Get-FileHash .\ChineseRailOS-0.1.0-alpha.2-Win64.zip -Algorithm SHA256
Get-FileHash .\ChineseRailOS-0.1.0-alpha.2-TestMaps.zip -Algorithm SHA256
```

结果必须和 Release 页及资产清单一致。分别解压到新的可写目录，不要把不同架构覆盖到同一目录。

## 启动程序

1. 运行 `ChineseRailOS.exe`。
2. 从“模式 → 语言”选择“简体中文”，退出并重新启动，确认设置保持。
3. 若系统提示缺少 `rtl290.bpl`、`vcl290.bpl` 或 `cc64*.dll`，保留完整截图和包内 `RUNTIME-DEPENDENCIES.json`，不要从互联网单独下载 DLL。
4. 首次测试建议断开 RAD Studio/开发机共享路径，确认程序只使用 ZIP 内运行库。

## 使用五张地图

地图包按“上海虹桥、南京南站、南通、秦皇岛枢纽、南京枢纽”排列：

- `source`/`maps` 中保存有授权的 Rail Route 原始转换输入，可用于复测转换器；
- `converted` 中保存对应 `.dev` 草稿时，可通过“文件 → 加载线路”打开；
- `.dev` 是转换草稿，不是已经通过 Track Build 的 `.rly`。出现近似轨道、缺口或不完整时刻表属于需要记录的转换结果，不能静默当作可运营线路。
- alpha.1 的地图草稿存在斜向连接标签错误，已由 alpha.2 取代；不要混用两个版本的 TestMaps ZIP。
- alpha.2 对每个相邻轨道执行双向校验，并在报告中记录复杂节点拆分。截图仅用于本机对照，不能替代 Track Build 检查。

复测转换器不要求安装 .NET SDK：解压自包含的 `RailRouteConverter` 资产后，从 PowerShell 运行其 CLI，对五个输入逐一执行 `analyze` 或 `convert`。所有输出写入地图包之外的新目录，避免覆盖测试输入。

## 反馈要求

按 `Docs/ACCEPTANCE_TEST_PLAN_ZH_CN.md` 记录架构、Windows Server 版本、Git 提交、复现步骤和截图。缺陷报告不要再次附加地图源文件；只需写地图名称、包版本、清单 SHA-256 和转换诊断代码。
