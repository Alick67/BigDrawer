# 叠页（BigDrawer）

> 轻量级 Windows 11 液态玻璃桌面美化与「应用 + 文件」收纳工具。基于 C# / WPF / .NET 8 构建，**零第三方 NuGet 依赖**，托盘待机工作集内存仅约 **12–16 MB**。

**核心原则：不复制、不移动原文件。** 只读取你指定的目录与快捷方式，在本地建立索引与分类层，文件始终保留在原有位置。

---

## 核心特性

- **一体式液态玻璃主界面**
  - 自绘连续曲率圆角（`SquircleBorder`），纯透明磨砂玻璃背景，失焦同样通透。
  - 支持 **标准**（全高圆角栏，图标 + 文字）与 **极简胶囊**（居中圆头窄栏，仅图标）双侧边栏样式实时切换，共享滑动选中胶囊。
  - 全窗居中悬浮搜索框，底部应用滚动时实时高斯模糊与动态羽化渐变消失；支持聚焦隐藏占位文字、点击外部/按 `Esc` 失焦。
  - 支持浅色 / 深色 / 按时段自动切换主题，主界面与桌面分组框不透明度独立调节，提供「抽纸式」展开动画与固定居中尺寸调节。
  - 无边框悬浮 `48×48` 应用图标，网格 / 列表双视图切换。
- **底部悬浮应用栏（Dock）**
  - 解锁状态下可自由拖动，按住 `Shift` 拖动自动水平居中；支持可选玻璃边框与锁定/解锁。
  - 通过桌面图层固定避免 `Win+D` 显示桌面时被隐藏，图标悬停居中弹性放大。
  - 内置自绘轻量后台应用栏按钮，直接展开后台托盘图标，不唤醒已隐藏的 Windows 任务栏。
- **桌面分组框（可选）**
  - 可在设置或系统托盘中按需开启，支持独立不透明度、折叠/展开与位置锁定。
- **极速启动与低资源占用**
  - 持久化启动缓存（`apps-cache.json`）秒开，非紧急维护（自启路径校验、过期图标缓存清理、增量刷新）统一延后至启动 2 分钟后执行。
  - 收起到托盘后自动回收工作集内存，内置单实例防重开与开机自启动开关。
- **收纳、搜索与指引**
  - 自定义一级分类、应用归类、文件夹递归树形分类；支持绿色软件主程序识别与网址/快捷方式收纳。
  - 支持文件名、拼音首字母、标签与备注搜索；首次启动提供 4 步简洁操作指引。

---

## 界面预览

| 深色 · 标准侧边栏 | 深色 · 极简胶囊侧边栏 |
| :---: | :---: |
| ![深色标准](docs/screenshot-dark.png) | ![深色极简胶囊](docs/screenshot-capsule.png) |

| 浅色 · 极简胶囊侧边栏 | 设置界面 |
| :---: | :---: |
| ![浅色极简胶囊](docs/screenshot-light.png) | ![设置界面](docs/screenshot-settings.png) |

---

## 构建与运行

环境要求：**Windows 10/11** + **.NET 8 SDK**（仅运行便携版时需 .NET 8 Desktop Runtime）。

```powershell
# 源码直接运行（Debug）
powershell -ExecutionPolicy Bypass -File .\build.ps1 run

# 编译 Release
powershell -ExecutionPolicy Bypass -File .\build.ps1 build

# 发布便携版到 dist\（保留 dist\data\）
powershell -ExecutionPolicy Bypass -File .\build.ps1 publish

# 发布自包含单文件（首次需联网还原 runtime pack）
powershell -ExecutionPolicy Bypass -File .\build.ps1 installer
```

构建安装包（产出轻量在线版与离线完整版）：

```powershell
powershell -ExecutionPolicy Bypass -File .\installer\build_installer.ps1
```

> 便携版运行：双击 `dist\BigDrawer.exe`。

---

## 数据存储位置

| 模式 | 判定条件 | 数据路径 |
| --- | --- | --- |
| 便携版 | 程序目录存在 `portable.flag` | `dist\data\` |
| 安装版 | 不存在 `portable.flag` | `%APPDATA%\大抽屉\` |
| 自定义 | 设置环境变量 `BIGDRAWER_HOME` | 指定目录 |

调试日志：设置环境变量 `BIGDRAWER_TRACE=1` 后写入同目录的 `trace.log`。

---

## 目录结构

```text
大抽屉/
├─ README.md
├─ build.ps1                      构建与发布脚本
├─ docs/                          文档与界面预览图
├─ installer/                     安装包构建脚本与安装器源码（SetupProgram.cs / setup.iss）
├─ src/
│  ├─ BigDrawer/                  叠页主程序（C# / WPF / .NET 8）
│  │  ├─ Assets/                  应用图标（app.ico）
│  │  ├─ Controls/                连续曲率圆角控件（SquircleBorder）
│  │  ├─ Models/                  数据模型
│  │  ├─ Services/                扫描、缓存、图标、托盘、桌面固定、主题、设置、自启等服务
│  │  ├─ Themes/                  浅色 / 深色主题资源
│  │  ├─ ViewModels/              主视图模型
│  │  └─ Views/                   设置、引导、底部栏、自绘后台栏、桌面分组框与弹窗
│  └─ BigDrawer.Uninstaller/      独立卸载工具
└─ .gitignore
```

---

## 卸载

可通过安装版自带卸载程序或独立卸载工具移除；卸载时可选择备份本地收纳库数据到桌面，不会影响原始文件与软件本体。
