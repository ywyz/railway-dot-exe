# RailOS 离线语音服务

本文描述 M2 语音核心的边界、配置和后续接入方式。RailOS 版本以本机
`railroutehelper` 的语音行为为功能基线，但独立设计和实现，不复制其 C# 源码、音频
文件或在线 TTS 协议实现，也不依赖淘宝试用版或其他第三方汉化程序。

## 架构

- `VoiceEvent.h/.cpp` 定义结构化调度事件、默认优先级、去重键和中文消息格式化。
- `VoiceService.h/.cpp` 提供非阻塞生产者 API、有界优先队列、节流配置和后台输出。
- `IVoiceOutput` 将事件队列与实际输出分开；首个实现使用本地 WAV 与 Windows SAPI。
- SAPI 和 COM 只在语音工作线程初始化、调用和释放，调度主线程不等待语音播放。

事件覆盖列车即将进入/已进入辖区、准备发车、晚点、即将通过、到站停车、已发车、
通过、调向、SPAD、紧急制动、脱轨、碰撞和自定义安全提醒。业务代码只填写车次、
方向/终点、本站与下一站、股道、停站时间、计划时间、早点/晚点分钟等字段，不得自行
拼接中文句子。

## 与 Rail Route Helper 对齐的输出能力

- 后台顺序播放，安全事件仍可按优先级抢占普通播报；
- 语速使用 1–7 档并提供异步试听；
- 枚举已安装的桌面 SAPI voice，自动模式优先简体中文，所选 voice 持久化；
- 可选本地音频包提供完整播报 WAV，缺失或播放失败时回退 TTS；
- 默认完全离线，不实现或启用任何在线后端。

在线 TTS 只允许作为独立、默认关闭的插件，接口、隐私、凭据和降级边界见
`Docs/ONLINE_TTS_PLUGIN.md`。

仓库不携带 `railroutehelper` 或商业版本的任何 WAV/MP3。音频包放在
`VoicePacks/zh-CN`，文件名由 `tools/VoicePack/Get-VoiceClipName.ps1` 根据完整中文播报
确定；制作或发布音频包必须另行取得可再分发授权。

## 过载、节流和关闭

默认队列上限为 32。消费者总是选择最高优先级事件，同优先级保持 FIFO。队列满时，
高优先级新事件可淘汰最旧的最低优先级事件；同级或更低优先级的新事件被丢弃。
同一“事件类型 + 车次 + 位置”在冷却期内只接受一次。晚点事件默认冷却 120 秒，
安全事故默认 5 秒，其余一般事件默认 30 秒。

`SetEnabled(false)` 会清空待播队列并中断当前播报。析构和 `Stop()` 会通知 SAPI 取消，
且主线程只等待配置的有限时长（默认 250 ms，硬上限 1000 ms）。工作线程持有独立的引用计数状态；
即使异常 COM 调用超过等待上限，服务对象销毁后也不会形成悬空访问。

## 配置 API

`TVoiceServiceConfig` 提供总开关、总音量、1–7 语速、SAPI token、本地音频包目录、
队列上限、关闭等待上限，以及每种事件的开关、音量和冷却时间。音量均限制在 0–100，
最终音量为总音量乘以事件音量。
运行期间可以调用：

- `SetEnabled`；
- `SetMasterVolume`；
- `SetEventEnabled`；
- `SetEventVolume`。

`Statistics()` 可检查接受、播报、节流、丢弃、淘汰和输出失败计数。
`LastStatus()` 返回稳定的 `voice.status.*` 资源键；界面和诊断信息必须通过当前语言资源解析，
避免英文模式出现硬编码中文。SAPI 初始化、回退和后台故障均有对应的中英文资源。

主界面的“语音播报 → 语音设置…”打开 `VoiceSettingsUnit` 构造的模态 VCL
对话框。它提供总开关、系统 voice/自动选择、1–7 语速、0–100 音量、运营事件、
安全事件、试听、后端状态和复制诊断。所有标题和控件文字来自 locale 资源；确认后
沿用 `Config.txt` 中现有的 `Voice*` 项持久化，取消时恢复试听临时改变的 voice、
语速和音量。复制的诊断仅含应用版本、界面语言、窗口可见状态、总开关和后端状态，
不含线路/时刻表正文、个人路径、用户名或播报事件内容。

## 离线音频包授权清单

发布独立 WAV/MP3/OGG/FLAC 包前，必须提供符合
`tools/VoicePack/voice-pack.schema.json` 的 `manifest.json`。每个片段声明稳定语音键、
相对路径和 SHA-256；清单同时声明作者、来源、版本、语言及许可证。验证器拒绝路径
穿越、重复键/文件、哈希漂移、缺失文件和未在清单中声明的音频：

```powershell
pwsh -NoProfile -File tools/VoicePack/Test-VoicePack.ps1 -Manifest <pack>\manifest.json
pwsh -NoProfile -File tests/VoicePack.Tests.ps1
```

清单通过只证明结构和完整性，不替代维护者对许可证兼容性和实际再分发授权的审核。

## 中文语音降级

SAPI 首先枚举 `Language=804`（简体中文）voice。系统没有中文 voice 时继续使用
Windows 默认 voice，并在 `LastStatus()` 留下警告；SAPI 本身不可用时仅禁用输出，
不会向调度循环抛异常。程序不会自动联网下载 voice。

Windows 10/11 可在“设置 → 时间和语言 → 语音”中由用户自行安装中文语音包。

## 业务接入示例

下例只是调用形态；事件应放在既有业务状态真正发生的分支中，避免从界面文字反推：

```cpp
TVoiceEvent event(veTrainEnteredArea);
event.TrainId = TrainHeadCode;
event.Location = EntryLocation;
event.PlannedTime = TimetableTime;
VoiceService->Enqueue(event);
```

SPAD 使用 `veSignalPassedAtDanger`，默认已是最高优先级。语音服务应由主窗体或应用
生命周期所有者持有；关闭程序时先调用 `Stop()`。

## 测试

`tests/VoiceEventTests.cpp` 是无音频纯逻辑测试，验证中文格式、结构化字段、事故优先级
和去重键。非 Borland Windows C++ 编译器可执行：

```powershell
cl /std:c++17 /EHsc /I. tests\VoiceEventTests.cpp VoiceEvent.cpp /Fe:VoiceEventTests.exe
.\VoiceEventTests.exe
```

在 C++Builder 中应另外用 fake `IVoiceOutput` 做服务级测试，覆盖：容量 1 时高优先级
淘汰、重复节流、总开关清队列、逐事件禁用、音量合成和 250 ms 关闭上限。语音、
本地化文件已经加入 `railway.cbproj`，并已用 C++Builder 12.1 Clang Win32 编译器编译。

当前仓库还提供 `tests/VoiceServiceContract.Tests.ps1`，静态核对事件、队列、SAPI/WAV
回退、有限关闭、主菜单和语音设置接入契约。2026-08-04 已用 C++Builder 12.1
分别完整编译 Win32、Win64，均为 0 warning / 0 error。

## M2 集成验收

1. 在受支持的 C++Builder 下编译 Win32 和 Win64 目标。
2. 安装中文 SAPI voice 后触发一次“进入辖区”和一次 SPAD/事故事件。
3. 验证调度界面不因播报卡顿，并检查中文车次和站名。
4. 在播报期间关闭总开关和退出程序，确认播报取消且界面及时响应。
5. 在无中文 voice 和无可用 SAPI voice 的环境分别验证安全降级。
