# 版本台账（RELEASES.md · 仅主对话维护）

规则：附注 tag 永不删除/移动；main 永不 force-push；已推送提交不 rebase 改写；每正式版本建 GitHub Release 附当时编译的 `桌面计时器.exe`；每个节点 `git fsck --full` + 远端哈希比对。

| 版本 | 版本名 | Tag / Commit | 日期 | 内容特征 | 状态 / PR / Issue | 完整性核验 |
| --- | --- | --- | --- | --- | --- | --- |
| v1.0.0 | 四模块基线 | tag `v1.0.0`（commit `94b1060`） | 2026-12-31 | 正计时/倒计时/番茄钟/定时提醒四模块；DateTime.Now/Stopwatch 时间戳；系统音+置顶弹窗 | 有效基线 | `git fsck --full` 通过，远端 tag 一致，Release 附 exe |
| v1.0.1 | 结构拆分·契约版（首次尝试） | tag `v1.0.1`（commit `bf9cc78`） | 2026-12-31 | 仅包含删除旧 DesktopTimer.cs 的误提交（git add 含已删除路径致 add 中止） | **已作废（prerelease）·勿用** | 保留历史备查，永不移动 tag |
| v1.0.2 | 结构拆分·契约版（正式并行基线） | tag `v1.0.2`（精确 commit 见 tag 注解与 Release） | 2026-12-31 | 完整多文件拆分（行为与 v1.0.0 一致）；ITimerEngine 契约+参考实现；多文件 build.ps1；契约文档+三份 SPEC+定稿 UI 设计稿 | **正式有效（三个 worktree 共同起点）** | GUI 冒烟通过 + 8 项契约断言全过 + fsck + 远端哈希一致 |
| v1.1.0 | 计时内核·单调时钟版 | tag `v1.1.0`（精确 commit 见 tag 注解与 Release） | 2027-01-01 | 倒计时/番茄钟引擎切换为 GetTickCount64 单调时钟（抗系统改时间）；SettingsStore 原子落盘与容错；SingleInstance 单实例互斥与激活信号；合并 main 脚本 BOM 修复 | 有效正式版（PR #10，Issue #5/#9 闭环） | 合并后编译 + PS5.1 自测386断言 + QA79测试全过；推送后核验 fsck 与远端哈希 |
| v1.2.0 | 状态化界面·强提醒版 | tag `v1.2.0`（精确 commit 见 tag 注解与 Release） | 2027-01-01 | 定稿 UI（左上角使用介绍卡片+功能导航四白卡+8浅色pastel主题）；四态按钮/输入锁定与空闲改值联动、快捷预设、计圈最快绿最慢红；强提醒单例+60s自停+FlashWindowEx；托盘/置顶/标题/确认防误操作/快捷键/设置记忆；M1单调时钟全集成 | 有效正式版（PR #7，Issue #1/#2 闭环） | 合并 main 后编译 + 前端886断言 + 后端386断言 + QA79+37 全过（PS5.1） |
| v1.3.0 | 检验基座·全量自测版 | tag `v1.3.0`（精确 commit 见 tag 注解与 Release） | 2027-01-01 | 可行性检验报告（提前14分钟交付）；契约逻辑测试集（79项核心+37项主题配色）；GUI冒烟测试与防假绿自测（smoke-gui-selftest 20场景）；M1-M3 人工验收勾选清单（尺寸文案已对齐实际620×560等） | 有效正式版（PR #12，Issue #8/#11/#13 全部闭环） | PS5.1 下编译+79/37+386+886断言全过，smoke-gui 5连跑 PASS 零告警零错误，防假绿自测20/20 |
