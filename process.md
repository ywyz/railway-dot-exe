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

本节在最终推送、合并、构建和 Release 上传后补全，以 GitHub Actions 运行链接、合并提交、资产名及 SHA-256 为权威证据。

## 不在本轮范围

- 不创建或推送 AlbertBall 上游 PR。
- 不等待另一台 Windows Server 的人工测试结果；已知人工验收项会保留在 Alpha Release 说明中。
- 不把 Steam、Workshop 缓存、本机绝对路径、地图内容或生成报告提交到 Git。
