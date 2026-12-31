# 版本台账（RELEASES.md · 仅主对话维护）

规则：附注 tag 永不删除/移动；main 永不 force-push；每版本建 GitHub Release 附当时编译的 `桌面计时器.exe`；每个节点 `git fsck --full` + 远端哈希比对。

| 版本 | 版本名 | Tag / Commit | 日期 | 内容特征 | PR / Issue | 完整性核验 |
| --- | --- | --- | --- | --- | --- | --- |
| v1.0.0 | 四模块基线 | tag `v1.0.0`（指向 `94b1060`） | 2026-12-31 | 正计时/倒计时/番茄钟/定时提醒四模块；DateTime.Now/Stopwatch 时间戳；系统音+置顶弹窗 | 基线 | `git fsck --full` 通过，远端 tag 已推送，Release 附 exe |
| v1.0.1 | 结构拆分·契约版 | tag `v1.0.1`（精确 commit 哈希见 tag 注解与 Release 说明） | 2026-12-31 | 单文件拆为多文件（行为与 v1.0.0 一致，GUI冒烟+8项契约断言通过）；ITimerEngine 契约+参考实现；多文件 build.ps1；三份任务书与契约文档 | — | git fsck + 远端 tag 哈希核验后推送 |
