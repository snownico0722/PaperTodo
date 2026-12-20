# 正在推进 / In Progress

[可直接安装的 Web 源码](../../plugins/sample.in-progress.web/)使用插件 API 2.2，无需编译。将整个 `sample.in-progress.web` 目录复制到 PaperTodo 程序旁的 `plugins/` 下，重启并启用插件。新建空白笔记纸，在右键菜单的「正文类型」中选择「正在推进」。

- 在任意待办旁点「推进」，再点「移出」可取消。纸片折叠或隐藏时仍可操作。
- 在汇总纸上点 × 只移出该项，勾选则完成原待办。任务按加入顺序排列。
- 每个工作区独立保存纸片和待办 ID。删除汇总纸会停用行内入口，重新创建后可恢复仍未完成的选择。

在仓库根目录运行 `node --test tests/PaperTodo.ProtocolPolicyChecks/InProgressSampleChecks.cjs` 检查跨纸选择、重载、完成和删除。
