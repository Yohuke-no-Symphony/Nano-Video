# Visual Music 开发约定

使用中文沟通，保留 API、命令和报错原文。改动前检查当前分支、未提交文件及[模块边界](docs/architecture.md)。只在用户明确要求时提交本次改动。

## 实现

- 从仓库根目录使用 `global.json` 指定的 SDK。公共编译设置放在 `Directory.Build.props`，NuGet 版本放在 `Directory.Packages.props`。
- C# 用 Allman 风格，控制语句带花括号，每个文件只有一个显式声明访问级别的顶层类型。变量用 camelCase，属性用 PascalCase，常量用 ALL_UPPER。
- Avalonia 采用 MVVM 和编译绑定。视图负责布局和交互，工程状态及计算逻辑留在模型与服务中。
- 参考作品的媒体、谱面、曲绘和个人路径留在本地。产品节点只使用工程配置和输入数据。

## 验证

测试放在 `Tests/`。先运行涉及模块，再按改动范围执行 [README](README.md) 中的构建和测试。UI 变更同时核对无头测试与实际窗口，分别说明运行环境及未验证平台。结束本次启动的应用，清理临时文件。
