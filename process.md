# ChineseRailOS Alpha 测试交付处理记录

更新时间：2026-08-04（Asia/Shanghai）

## 本轮目标

- 为没有安装 Steam 的 Windows Server 准备可直接下载的 ChineseRailOS Win32/Win64 测试包。
- 将五张已获授权的 Rail Route 地图做成独立 Release 资产，不写入 Git 历史。
- 完成第二轮界面汉化、语音高风险代码审阅和 Alpha 预发行准备。
- 通过 fork 内 PR 合并变更，持续检查远程 CI；不向 AlbertBall 上游创建 PR 或推送。

## 任务拆分

1. 地图分发：定位授权源文件，重新转换，生成确定性 ZIP、清单和 SHA-256，并验证无 Steam 解压使用路径。
2. 汉化与语音：清理运行时可见英文，补齐 `en-GB`/`zh-CN` 资源和自动检查，审阅语音队列、退出及失败回退。
3. 发布工程：验证 Win32/Win64 构建和 Redist 依赖，生成程序 ZIP、校验文件与 GitHub 预发行版。
4. 远程交付：更新并合并 fork PR，确认 GitHub Actions 和 Release 资产可见、可下载。

## 授权地图清单

地图按约定顺序处理。Rail Route 应用 ID 为 `1124180`。

| 顺序 | 地图 | Workshop ID | 转换输入 | 输入 SHA-256 |
| --- | --- | --- | --- | --- |
| 1 | 上海虹桥 | `2614375965` | `level.txt` | `0993411bb693b155aecd8835f2b48a538037e715abeb84cf785f6c2bfd873273` |
| 2 | 南京南站 | `2544936506` | `level.txt` | `d06b91db8cdc444c07d1466f61c8a8976020a6469842ea2c6340252f51fa64f8` |
| 3 | 南通 | `3333279742` | `savedMap.bytes` | `fdf78a832cfec7912fdf73134c0b8be2a692bb1358f060100e11d8213a9c901b` |
| 4 | 秦皇岛枢纽 | `3722742981` | `savedMap.bytes` | `1540d814f6a2e88d1423569b074d7d83eab13f7a21d28bfae7b655db3eebb75a` |
| 5 | 南京枢纽 | `2603402768` | `savedMap.bytes` | `1d4a47e5106636e0ea524270af5e726bf2241e74d707852d4d82192211d1e245` |

用户已确认上述测试地图具有合法授权。源地图、转换结果、报告和预览不提交仓库，只放入本次 fork 的 GitHub 预发行资产。地图包清单明确标注其授权用途，不能据此推定其他 Workshop 内容也获得授权。

## C++Builder 与运行库边界

- 基线：C++Builder 12.1 Athens Community Edition（BDS 23.0），Win32 与 Win64 Release。
- 运行库只从安装目录 `Studio\23.0\Redist\win32` 或 `Redist\win64` 收集，并以最终 EXE 的实际导入表为准。
- 不从 IDE `bin` 目录复制文件，不修改 BPL/DLL，不附带设计期组件。
- 安装自带 `radstudio_deploy_en.htm` 的 2.2/2.3 节确认 Redist 中标记可再分发的运行时仅用于执行本产品生成的程序；本轮打包器同时校验来源目录、架构和哈希。
- 安装自带 Community Edition 许可规定仍适用，包括资格、收入和使用限制；本次为免费 Alpha 测试交付。

## 验证与远程结果

### Fork 内 PR 与 CI

- 主实现 PR：[ywyz/railway-dot-exe#1](https://github.com/ywyz/railway-dot-exe/pull/1)，已合并，squash 提交 `c99cea88f52dacc955581657dcb1aa6c87015a24`。
- 发布命令作用域修复 PR：[ywyz/railway-dot-exe#2](https://github.com/ywyz/railway-dot-exe/pull/2)，已合并，squash 提交 `de32db2879b6c41b1ab091b47a10490ab51cc2c8`。
- PR #1 的 push/PR 质量门禁均成功：[30911045168](https://github.com/ywyz/railway-dot-exe/actions/runs/30911045168)、[30911049451](https://github.com/ywyz/railway-dot-exe/actions/runs/30911049451)。
- PR #2 的 push/PR 质量门禁均成功：[30911913150](https://github.com/ywyz/railway-dot-exe/actions/runs/30911913150)、[30911938565](https://github.com/ywyz/railway-dot-exe/actions/runs/30911938565)。
- 最终合并提交的默认分支质量门禁成功：[30912066181](https://github.com/ywyz/railway-dot-exe/actions/runs/30912066181)。
- 所有操作只发生在 `ywyz/railway-dot-exe` fork；`upstream` push URL 保持为 `DISABLED`，未创建 AlbertBall 上游 PR。

### 本地构建与自动检查

- C++Builder 12.1 / BDS 23.0 Win32、Win64 Release 均以退出码 0 完整编译和链接。
- `en-GB`/`zh-CN` 共 367 个对齐资源键；UTF-8、占位符、fallback、核心 caption 泄漏检查通过。
- 第二轮静态审计从 745 个候选降到 552 个。候选仍包含构造期英文 fallback、诊断/文件格式文本和动态名称，不能据此宣称界面已无英文。
- 语音服务合同、语音包、发布工具、上游范围和派生内容边界测试通过；修复了 `Enqueue`/`Preview` 与 `Stop` 的停机竞态。
- Rail Route 转换器 Release 构建为 0 警告、0 错误，20/20 测试通过。
- 授权地图包包含 5 个原始输入、5 个结构有效的 `.dev` 草稿和 2 个有效 `.ttb`；五图重新解析、DEV/TTB 校验和 ZIP 安全/哈希检查通过。
- Win32、Win64 打包程序分别保持运行至少 5 秒，没有因依赖缺失提前退出。
- 自包含转换器在故意无效的 `DOTNET_ROOT` 下仍成功分析上海虹桥：1050 节点、759 边、107 服务，退出码 0。

### GitHub 预发行版

- 版本：[ChineseRailOS v0.1.0-alpha.1](https://github.com/ywyz/railway-dot-exe/releases/tag/v0.1.0-alpha.1)。
- 标签和 `RELEASE-MANIFEST.json` 均指向 `de32db2879b6c41b1ab091b47a10490ab51cc2c8`。
- GitHub 上 6 个资产均处于 `uploaded` 状态；重新下载后按远端 `SHA256SUMS-release.txt` 复算，5 个被列入清单的资产全部一致，远端资产总数为 6。

| Release 资产 | SHA-256 |
| --- | --- |
| `ChineseRailOS-0.1.0-alpha.1-Win32.zip` | `18c499ee0f3cd25d6a31725a50d715627d9a71979d83b66652248870fc25378c` |
| `ChineseRailOS-0.1.0-alpha.1-Win64.zip` | `29cba8caeab0b11a3a381c1128012217adca56d6b769b7caddd2039dda6ae8aa` |
| `ChineseRailOS-RailRouteConverter-0.1.0-alpha.1-win-x64.zip` | `fd3889ec03e0e9051b760f48e293e8dd9ed090bc721f897c77ddbf873009ca0b` |
| `ChineseRailOS-0.1.0-alpha.1-TestMaps.zip` | `878684217b335aa2d9bc60e28c33e91476649d2fb7972a42a8c26b6fbc816057` |
| `RELEASE-MANIFEST.json` | `24a18de6b932a7368d7ffc78557df894085dfe79b68af0b90f4e3a167912d862` |
| `SHA256SUMS-release.txt` | `61aeac0b11cc749d92941b3d23477efc345a0a6d8e7693a0c5119d331d08130d` |

测试地图资产是转换器回归与 Track Build 输入，不是可直接运行的 `.rly` 线路包。服务器测试无需安装 Steam；安装与反馈步骤见程序 ZIP 内的 `Docs/WINDOWS_SERVER_TEST_ZH_CN.md`。

## 不在本轮范围

- 不创建或推送 AlbertBall 上游 PR。
- 不等待另一台 Windows Server 的人工测试结果；已知人工验收项会保留在 Alpha Release 说明中。
- 不把 Steam、Workshop 缓存、本机绝对路径、地图内容或生成报告提交到 Git。
