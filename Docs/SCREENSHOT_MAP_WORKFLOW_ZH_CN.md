# Rail Route 截图辅助线路转换与验收

## 结论

Rail Route 截图可以参与生成流程，但不应作为唯一数据源。ChineseRailOS alpha.2 采用混合方案：

1. `level.txt` 或 `savedMap.bytes` 提供可验证的网格、连接方向和对象语义；
2. 合法截图只在本机用于几何对照，检查轨道位置、斜线方向和站场总体形状；
3. 转换器按 RailOS 轨道标签目录生成 DEV，并对每一条相邻连接执行双向校验；
4. 最终仍须在 RailOS Track Build 中检查近似道岔、信号、入口和站台，再另存为 RLY。

纯截图能够较好识别白色线段和红色信号标记，却不能可靠区分以下信息：

- 平面交叉与互不连通的立交；
- 道岔内部允许的进路及默认位置；
- 信号方向、类别、自动闭塞或传感器语义；
- 轨道长度、限速、站台名称和时刻表引用。

因此，程序不会用像素相似度猜测这些运营语义，也不会在猜测失败时静默输出一张看似完整的地图。

## alpha.2 对断线问题的处理

alpha.1 只覆盖少量通用 RailOS 标签，斜向轨道和复杂道岔可能退化为错误标签，造成南通、上海虹桥等地图在 RailOS 中显示为分散短线。alpha.2 做了三层修复：

- 解析旧 `level.txt` 的紧凑轨道字母表，包括弯道、道岔、端点以及“基础轨道＋信号覆盖”组合；
- 统一维护 RailOS 外部连接方向到 DEV 标签的映射，不再用直线标签兜底；
- 将单个 RailOS 格无法表达的三至五方向节点拆成相邻单元，并要求所有连接均存在反向邻接。

如果转换后仍有无法表达的节点，转换器返回 `RAILOS_CONNECTION_MASK_UNSUPPORTED` 并且不写出半成品 DEV。

## 本机截图验收步骤

1. 使用固定的原始文件 SHA-256 转换地图，把 DEV、JSON 报告和 SVG 拓扑预览写到仓库外的新目录。
2. 在 Rail Route 中以相同缩放级别截取目标区域；不要裁掉用于定位的站台端部或线路边界。
3. 并排查看 Rail Route 截图、转换器 SVG 预览和 RailOS Track Build。逐段检查水平、垂直及两种 45 度斜线。
4. 对报告中的 `RAILOS_JUNCTION_SPLIT_APPROXIMATE`、`RAILOS_SIGNAL_GEOMETRY_APPROXIMATE`、`RAILOS_TERMINAL_GEOMETRY_APPROXIMATE` 逐项人工确认。
5. 只有在 Track Build 无断点、入口方向正确且业务语义已复核后，才保存为可继续测试的 RLY。

截图、Workshop 源文件、转换后的 DEV/RLY/TTB 和完整本机报告均不提交到 Git。发布包也不得附带截图，除非另有明确授权。
