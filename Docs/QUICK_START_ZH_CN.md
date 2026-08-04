# RailOS 中文社区版快速入门

适用基线：RailOS `Post_v2.23.4_Dev`；社区版开发分支 2026-08-03。

## 启动与语言

启动程序后，从“模式（Mode）→ 语言（Language）”选择“简体中文”。选择结果写入
RailOS 原有配置文件；若语言文件缺失或单个词条损坏，程序自动使用英国英语，不会
中断调度。当前版本优先覆盖主菜单、文件对话框与核心状态词，未迁移的上游界面仍会
显示英文。

## 加载线路和时刻表

1. 从“文件→加载线路”打开 `.rly`；转换器生成的 `.dev` 应先在轨道编辑模式检查、
   修正并另存，不能直接视为可发布线路。
2. 从“文件→加载时刻表”打开 `.ttb`。
3. 进入运行模式前处理程序给出的连通性和时刻表错误；转换报告中的“近似”和“人工
   处理”项目不能忽略。
4. 选择运行模式、起始时间并开始会话。先在暂停状态检查入口、信号、道岔和首班车。

## 基本调度

- 点击信号或线路元素建立进路；道岔位置、闭塞占用和信号显示必须与预期一致。
- 列车进入辖区后，列车信息和时刻表面板会显示当前服务与后续作业。
- 遇到信号冒进、碰撞或脱轨告警时先暂停运行，确认线路状态后再处理；不要把语音提示
  当作唯一安全信息来源。
- 保存会话前确认线路和时刻表来源未被移动。

## 中文语音

“模式→语音播报”提供总开关、列车进入播报、安全告警和音量。语音默认关闭，使用
Windows 离线 SAPI；优先选择简体中文声音，未安装时回退到 Windows 默认声音。语音
合成在后台运行，队列有上限和重复节流，关闭语音不改变模拟逻辑。

## 本机地图转换

转换器位于 `tools/RailRouteConverter`，需要 .NET 8。示例：

```powershell
dotnet run --project tools/RailRouteConverter/src/RailRouteConverter.Cli -- `
  analyze "C:\path\to\savedMap.bytes" --report "$env:TEMP\report.json"

dotnet run --project tools/RailRouteConverter/src/RailRouteConverter.Cli -- `
  convert "C:\path\to\level.txt" --output "$env:TEMP\draft.dev" `
  --timetable "$env:TEMP\draft.ttb" `
  --profiles tests/fixtures/RailRouteConverter/train-profiles.json `
  --report "$env:TEMP\conversion-report.json"
```

输入只读，输出不覆盖已有 `.dev`/`.ttb`。创意工坊地图、转换产物和本机报告默认仅限
私人测试；未取得作者明确授权或兼容许可证时，不得上传仓库或重新分发。

