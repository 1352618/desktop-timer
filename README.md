# 桌面计时器 (Desktop Timer)

![Logo](assets/logo.png)

一个简洁轻量的 Windows 桌面计时器，使用 **C# + WinForms** 编写，无需安装第三方依赖。

## ✨ 功能

- **正计时**：精确到 0.1 秒，支持开始、暂停、继续、重置
- **倒计时**：自定义时、分、秒，结束后弹窗并播放提示音
- **番茄钟**：自定义专注时长、休息时长与轮数，自动轮换专注与休息
- **定时提醒**：设定具体时间，支持每天重复，到点弹窗提醒

## 🚀 快速开始

### 直接运行
下载或直接运行仓库中的 **`桌面计时器.exe`**，双击即可使用（Windows 自带 .NET Framework 运行环境）。

### 从源码编译
环境要求：Windows + .NET Framework 4.x（系统自带 `csc.exe`）。

在项目根目录打开 PowerShell，运行：

```powershell
.\build.ps1
```

编译完成后会生成带有 Logo 图标的 `桌面计时器.exe`。

## 📁 项目结构

```text
.
├── DesktopTimer.cs      # 主程序源代码（界面 + 四个计时模块）
├── build.ps1            # 一键编译脚本
├── 桌面计时器.exe        # 编译好的可执行程序
├── 桌面计时器.ico        # 应用图标
└── assets/
    └── logo.png         # Logo 原图
```

## 🛠️ 技术栈

- C# / .NET Framework WinForms
- 基于系统时间（`DateTime.Now` / `Stopwatch`）计算剩余时间，切换页面不影响计时

## 📄 License

MIT
