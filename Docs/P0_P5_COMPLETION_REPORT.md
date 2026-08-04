# ChineseRailOS P0–P5 实施审查报告

审查日期：2026-08-04

本报告记录实现、自动化和本机授权测试证据。它确认 P0–P5 开发工作已经完成，
但不代替 `ACCEPTANCE_TEST_PLAN_ZH_CN.md` 中要求由维护者签字的公开发布验收。

## P0：验收闭环

- 提供中文验收计划、英文漏出缺陷模板和不含地图正文、个人路径或账号的诊断复制功能。
- Win32、Win64 Release 均由 C++Builder 12.1（BDS 23）成功构建并通过 PE 架构检查。
- 截图中报告的时刻表说明、状态栏、信号侧提示和 `.rly` 未就绪提示已进入稳定资源键；
  `Validate-Locales.ps1` 对这些核心文本设置硬编码回归检查。
- 完整截图巡检、中文路径安装和无 RAD Studio 机器启动仍属于发布候选的人工签字项。

## P1：可重复发布

- `tools/release/New-ChineseRailOSRelease.ps1` 构建或接收双架构 EXE，只从 BDS 23
  `Redist` 解析并复制递归运行库依赖，生成版本、依赖和 SHA-256 清单及确定性 ZIP。
- PE32/PE32+ 原生导入表解析可在 `tdump` 异常退出时安全回退；离线合成测试覆盖该路径。
- 内容门禁拒绝地图/时刻表、Workshop 路径、未授权音频和未声明 DLL/BPL；GitHub Actions
  运行语言、语音、转换器、发布和上游范围检查。
- 发布包必须包含 `THIRD_PARTY_NOTICES.md`，列明上游 RailOS、BDS 23 Redist、Windows
  语音/多媒体接口和转换器 NuGet 依赖；精确运行库文件与哈希由架构清单生成。

## P2：本地化与审计

- `en-GB` 与 `zh-CN` 当前各 276 个 UTF-8 JSON 键，键集合、占位符、逐键英文回退和
  核心界面硬编码检查通过。
- 审计器扫描 VCL DFM 和常见 UI sink，输出源码位置、建议键与人工状态。当前报告是
  待复核清单，不用全局允许规则掩盖旧版 RailOS 的次级窗口和诊断文本。
- 中文术语由 ChineseRailOS 维护者合入；涉及信号、闭塞、进路、调度命令和安全语义的
  改动至少需要一名铁路术语评审者。

## P3：离线中文语音

- 可视设置对话框提供总开关、系统 voice、1–7 语速、0–100 音量、运营/安全类别、
  试听、后端状态和非敏感诊断；设置沿用 `Config.txt` 持久化。
- 后端只返回 `voice.status.*` 资源键，避免英文模式泄漏硬编码中文；静态契约对此设有
  防回归检查。
- 事件优先级、去重、队列、分类静默、有限关闭、WAV 优先/SAPI 回退均保留；离线语音包
  清单验证路径、哈希、作者、来源、许可证、重复项和未声明音频。
- 在线 TTS 仍是独立可选插件边界，核心无云 SDK、密钥和网络请求。

## P4：Rail Route 转换器

- .NET 8 CLI 支持 `project init/validate/convert`，项目文件记录输入哈希、网格变换、
  覆盖/忽略规则、性能参数和授权元数据；输出默认不覆盖。
- 20/20 Release 测试覆盖严格模式、路径/重解析点穿越、TOCTOU 哈希、大小/深度限制、
  确定性、HTML/SVG 编码、报告差异和预览边界。
- 五张授权地图严格按上海虹桥、南京南站、南通、秦皇岛枢纽、南京枢纽顺序，以全新
  本机临时项目执行 init/validate/convert；节点/连线分别为 1050/759、1564/1312、
  2576/2662、20187/20446、13604/13989。所有源文件和生成物均未进入仓库。
- 转换报告明确保留未知字形、共享网格、无法等价的传感器/附件和站台方向等人工事项，
  不把近似转换描述成运营等价。

## P5：上游通用候选

- 候选从 `upstream/Post_v2.23.4_Dev` 独立建立，没有继承 ChineseRailOS 功能分支。
- fork 分支：`codex/upstream-localization-framework`；提交：`d901352`。
- 差异只有八个允许文件：语言中立 JSON 加载/英文回退/占位符、英文资源、语言菜单与
  持久化、项目注册、契约测试和候选说明。范围验证确认没有中文资源、品牌、语音、
  转换器、地图或中国线路术语。
- 候选 Win32/Win64 Release 和 16 键英文契约测试通过；分支只推到维护者 fork，未代为
  创建上游 PR。

复现范围检查：

```powershell
pwsh tools/UpstreamLocalization/Test-UpstreamLocalizationScope.ps1 `
  -RepositoryRoot ..\railway-dot-exe-upstream-l10n `
  -BaseRef upstream/Post_v2.23.4_Dev -HeadRef HEAD
```

## 仍需维护者签字的发布验收

- 在没有 RAD Studio/BDS `bin` PATH 的干净 Windows 10/11 上启动两种架构候选包。
- 按验收计划完成中英文界面截图巡检、语音试听/静默行为和最小线路运营。
- 对五图的复杂站场选择可控切片完成人工 Track Build 和运营检查；不得把本机源图、
  转换产物或完整报告上传到 GitHub。

这些项目不再需要新增框架代码，但在签字前，草稿 PR 不应标记为可评审，也不应创建
公开 Alpha 二进制发布。
