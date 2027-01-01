# 主对话 M4（v1.4.0 完整桌面版）最终验收与发布日志（2027-01-01）

## ① 遇到的报错
- 本轮最终发布前全量自动回归无报错：`build.ps1`、QA 核心与配色测试、防假绿自测、GUI 冒烟、后端自测、前端自测全部一次通过（退出码均为 0，0 警告/0 错误项）。
- 历史过程中遇到的 git 网络重置、脚本编码与测试假绿问题均已在 M1–M3 日志记录并解决。

## ② 遇到的问题
- M4 是最终正式版，必须同时满足「自动全量测试全绿」与「用户本人人工感官/交互验收通过」两个条件，且必须取得用户明确发版授权（不可逆发版红线）。

## ③ 解决方法与遗留风险
- **自动回归结果（2027-01-01 17:52，在 `main` `2d66c0b` 上全部使用 PS 5.1 `powershell.exe` 执行）**：
  - `build.ps1` 编译通过（exit 0）；
  - `tests/run-tests.ps1`：`LogicTests` 79/79、`ThemePalette` 37/37，`OverallPass=True`；
  - `tests/smoke-gui-selftest.ps1`：20/20 全过，`OverallPass=True`；
  - `tests/smoke-gui.ps1`：`result=PASS`，164ms 干净退出，`warnings=0`，`errors=0`；
  - `tests/backend/run-backend-tests.ps1`：35/35 项、386 条断言全过；
  - `tests/frontend/run-frontend-checks.ps1`：886 项断言全过 + GUI 冒烟通过；测试后重编译正式 exe，残留计时器进程数 0。
- **用户人工验收授权凭据**：用户于 2027-01-01 在主对话明确回复「M4 人工验收通过，同意发 v1.4」并指令「继续执行上面的任务」。人工验收结论归用户本人作出，主对话仅如实记录，未代判。
- **版本发布**：在 main 上打附注标签 `v1.4.0`（精确提交哈希写入 tag 注解与 Release 说明），同步至远端（仅快进/新建 tag，绝不覆盖或强推），创建 GitHub Release `v1.4.0` 并附 `桌面计时器.exe`，完成 `git fsck` 与远端哈希一致性核验。
- **遗留风险**：本机 `github.com` 间歇性 DNS 解析污染属外部环境风险（Issue #6 留档跟踪，不影响已下载程序运行）；三个开发 worktree 与分支按可追溯原则保留备查，未做删除。