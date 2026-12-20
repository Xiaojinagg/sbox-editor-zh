# sbox-editor-zh

**s&box 编辑器简体中文语言包的实验性实现。** 它在编辑器进程内用 Harmony 拦截界面文本，按本地词典显示中文；不修改 `.sbproj` 或任何已有的 s&box 文件。

当前公开版本：**0.2.5**。采用全局安装：把文件复制到 s&box 安装目录一次，之后用这个 s&box 打开任何项目都会自动显示中文，不需要逐项目配置。

已在 **s&box 26.12.18 / .NET 11** 上验证：安装后，没有本地语言文件的现有项目与全新项目都会自动加载并显示中文。

## 下载与安装

请从 [Releases](https://github.com/Xiaojinagg/sbox-editor-zh/releases) 下载 **`sbox-editor-zh-0.2.5.zip`**。不要下载 GitHub 自动生成的 Source code 压缩包来安装，那个不包含可直接拖入的目录结构。

1. 关闭 s&box 编辑器和 s&box 启动器。
2. 把 `sbox-editor-zh-0.2.5.zip` 全部解压。
3. 打开解压后的文件夹，里面应有 `addons`、`editor-plugins` 两个文件夹，以及 `安装说明.txt`、`LICENSE`、`THIRD_PARTY_NOTICES.md`。
4. 在 Steam 右键 s&box → **管理 → 浏览本地文件**，打开 s&box 根目录（包含 `sbox-dev.exe` 的那一层）。
5. 同时选中 `addons` 和 `editor-plugins` 两个文件夹，拖进 s&box 根目录。
6. 如果提示已有同名文件夹或文件，选择 **替换目标中的文件**。这里只是合并复制，不会删除原有文件。
7. 重新打开任意项目。顶部菜单应变为“文件、编辑、视图、游戏、场景、变换、工具、设置、调试、帮助”，并出现 **编辑器汉化** 菜单。

安装后的文件位置：

```text
<sbox 安装目录>\
├── addons\tools\Code\Editor\EditorZhGlobal\
│   ├── EditorZhBootstrap.cs
│   └── EditorZhTranslator.cs
└── editor-plugins\sbox-editor-zh\
    ├── 0Harmony.dll
    ├── LICENSE
    └── zh-cn.json
```

`addons\tools\Code` 里的源码会随基础编辑器库编译，所有项目编辑器都会加载它。`editor-plugins\sbox-editor-zh` 存放全局共用的 Harmony 和词典。

编辑器日志 `logs\sbox-dev.log` 中搜索 `EditorZh`，正常会看到：

```text
[EditorZh] Loading Harmony from '...\editor-plugins\sbox-editor-zh\0Harmony.dll'.
[EditorZh] EditorZh dictionary loaded: 356 entries from '...\editor-plugins\sbox-editor-zh\zh-cn.json'.
[EditorZh] Editor Chinese patch installed (module-init, 35 methods).
[EditorZh] Editor Chinese metadata patches installed (45 methods total).
```

### s&box 更新之后

`addons\tools` 属于 s&box 安装文件，更新可能覆盖全局代码。更新后如果菜单恢复英文，关闭 s&box，重新解压 Release 压缩包并把 `addons`、`editor-plugins` 再拖入 s&box 根目录即可。

## 菜单和词库

项目编辑器顶部会出现 **编辑器汉化** 菜单：

- **重新加载词库**：修改词典 JSON 后使用，不必重启编辑器；只改 JSON 不会自动重新加载。
- **切换回英文 / 切换回中文**：同一个菜单项来回切换。中文界面下菜单显示“切换回英文”，点击后立即恢复英文，菜单文字变为“切换回中文”；再点击一次恢复中文，菜单文字变回“切换回英文”。也可以重新打开编辑器，默认恢复中文界面。
- **输出未翻译文本**：把本次运行遇到但词典没有的字符串输出到日志，前缀为 `EditorZh [missing]`。
- **清除未翻译记录**：清空 missing 列表。
- **状态**：输出当前词典条目数、补丁方法和缺失数量。

词典位于 `<sbox>\editor-plugins\sbox-editor-zh\zh-cn.json`，格式是扁平的“英文原文 → 中文”JSON 对象。普通界面文本按完整内容精确匹配，保留首尾空白；缺失时保持英文。富文本提示（例如 Inspector 的 HTML Tooltip）会逐个翻译标签之间的文本节点，不修改标签和样式属性。

添加翻译：

1. 在编辑器使用 `编辑器汉化 → 清除未翻译记录`。
2. 打开或悬停要补充的界面。
3. 使用 `编辑器汉化 → 输出未翻译文本`，从日志复制 `EditorZh [missing]` 后面的原文。
4. 在 `<sbox>\editor-plugins\sbox-editor-zh\zh-cn.json` 中添加 `"英文原文": "中文"`。
5. 使用 `编辑器汉化 → 重新加载词库`。

保存 JSON 时使用 UTF-8。不要翻译用户数据（场景名、对象名、资源路径等）；它们不属于固定的启动词典。

## 当前覆盖

已验证的中文覆盖包括：

- 主菜单（文件、编辑、视图、游戏、场景、变换、工具、设置、调试、帮助）与子菜单项。
- 停靠面板标题、视图工具栏、控制台、层级、Inspector 的常用标题、按钮和占位符。
- 视口工具提示：全局空间、网格/角度吸附、运行、暂停、全屏、移动/旋转/缩放说明。
- Inspector 元数据的读取路径：`TypeDescription`、`MemberDescription`、常见 `SerializedProperty` 的标题、分组、描述（例如模型渲染器、碰撞体、刚体等）。
- 常见对话框、通用按钮、文件/布局相关文字，目前约 356 个词条。

未做到的部分：

- 没有完整翻译 s&box API 文档、每个组件的全部长说明、错误对话框和每个新版本新增文本；未命中词条保持英文。
- 不是自动在线翻译；长句、专业术语译文可能生硬或不准确。
- 不翻译游戏内 UI、Game 模式窗口，也不翻译 `sbox-launcher` 的 `Welcome to the s&box editor` 欢迎页。后者是项目加载前的独立程序，不加载本插件。
- 没有对每种字体和分辨率做完整视觉审查；已验证的是实时控件文本、元数据 getter、编译和加载日志。

## 工作原理

仓库中保留完整源码：

```text
Editor\EditorZh\EditorZhBootstrap.cs   Harmony 补丁、词库重载、补丁状态
Editor\EditorZh\EditorZhTranslator.cs  JSON 词典加载、精确匹配、HTML 文本节点翻译
Localization\EditorZh\zh-cn.json       356 条简体中文词条
Assets\ThirdParty\Harmony\             官方 Harmony 3.0.0-rc.11 net11.0 构建及 MIT 许可证
```

- `EditorZhTranslator` 从 s&box 安装目录的 `editor-plugins\sbox-editor-zh\zh-cn.json` 读取词典。
- `EditorZhBootstrap` 通过 `[ModuleInitializer]` 在编辑器程序集加载时安装补丁；`[EditorEvent.Frame]` 用于重试，`[EditorEvent.Hotload]` 用于重建。
- 补丁拦截 `Label.Text`、`Button.Text`、`Checkbox.Text`、`LineEdit.PlaceholderText`、`Option.Text/ToolTip/StatusTip`、`Menu.Title/ToolTip`、`Widget.WindowTitle/ToolTip/StatusTip` 等 setter。
- 菜单字符串入口、Qt 原生 `setText` / `setTitle` / `setToolTip` 也会经过翻译。
- Inspector 的 `TypeDescription`、`MemberDescription`、序列化属性文本 getter 加后缀；对于 `override` 的 getter 先 `GetBaseDefinition()` 再补丁。
- 启动最初 8 帧会重新提交已有控件文本；之后只每 30 帧刷新停靠窗口标题，避免把资源名、对象名当成界面文字改写。

翻译在编辑器进程内生效；关闭编辑器后补丁消失，下次启动时由全局源码重新加载。项目文件与游戏构建不会被修改。

## 依赖和许可

- Harmony `3.0.0-rc.11`，取自有 `net11.0` 目标的官方 NuGet 包；MIT License，原始许可证在 `Assets/ThirdParty/Harmony/LICENSE`。
- 需要 .NET 11 的 s&box 编辑器；旧版 s&box 可能不兼容这个 Harmony 构建。
- 本项目自己的源码和词典采用 MIT License，见根目录 `LICENSE`；第三方声明见 `THIRD_PARTY_NOTICES.md` 与 `Assets/ThirdParty/Harmony/LICENSE`。

## 风险与卸载

这是进程内方法补丁，不是 Facepunch 官方本地化接口：

- s&box 更新后内部控件类型或方法签名可能改变，导致部分补丁失效，极端情况下影响编辑器 UI。
- 全局安装会影响这台机器上所有项目编辑器；更新 s&box 后建议先确认菜单与 Inspector 正常。
- 与其他同样用 Harmony 修改这些方法或共用 Harmony 的插件可能冲突。
- 建议重要项目先备份；如果界面异常，按下面步骤删除。

关闭 s&box 后，手动删除这两个文件夹即可恢复英文：

```text
<sbox 安装目录>\addons\tools\Code\Editor\EditorZhGlobal
<sbox 安装目录>\editor-plugins\sbox-editor-zh
```

如果 `editor-plugins` 变空，可以一并删除；不要删除 `addons\tools` 等 s&box 自带目录。

## 已验证记录（s&box 26.12.18）

- 编辑器编译成功，0 error / 0 warning。
- 全局安装后打开没有本地汉化文件的现有项目：日志显示从 `editor-plugins\sbox-editor-zh` 加载 Harmony 和词典，自动安装 35 个核心方法与 45 个元数据相关方法；启动界面扫描 104 个中文字段、0 个其他英文（不计项目名/场景名和插件日志）。
- 另建一个全新的 `game.minimal` 项目直接打开：编译 `success=True, errors=0`，日志从全局目录加载 356 条词典；启动界面文本扫描 100 个中文字段、0 个其他英文。
- 元数据抽样：`ModelRenderer.Title` 返回“模型渲染器”，`Description` 返回“在世界中渲染模型。”，`Group` 返回“渲染”。
- 词典大小：356 条。
- 中英文切换：在中文界面执行“编辑器汉化 → 切换回英文”后，界面扫描中除了插件自己的“编辑器汉化”菜单名外，103 个原有界面字段全部恢复为英文，没有残留混合翻译；同一菜单项文字变为“切换回中文”，再点击一次后恢复中文界面与“切换回英文”标签。
- 仍保持英文的主要有 `60fps` 等帧率数值、`Ctrl`/`Shift`/`Alt` 键名、`CentralWidget` 等内部停靠名、项目/场景名、`Hammer` 专有名词和插件自己的日志。
