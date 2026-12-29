# 项目验证记录

本轮对应全仓审核后的本地工作区，问题、触发场景和修复说明见[审核记录](code-review.md)。

## 已执行

| 验证                 | 结果                     | 实际范围                                                           |
| -------------------- | ------------------------ | ------------------------------------------------------------------ |
| .NET 10 解决方案构建 | 通过，零警告、零错误     | 业务项目、Web、测试、离线 schema 工具                              |
| Web 集成前端构建     | 通过，零警告、零错误     | TypeScript 类型检查、Vite 生产构建及同源静态资源复制               |
| 后端回归             | **106/106 通过**         | MVC、认证、SQLite 事务、模型替身、SignalR、动态分组、通知、Quartz  |
| 前端回归             | **39/39 通过**           | 配置、消息分页与补读合并、访客快照、共享连接、邮件翻页、草稿及交互 |
| 前端全量 ESLint      | 通过                     | `frontend/src` 和 Vite 配置                                        |
| 真实宿主浏览器       | **6 组通过，页面异常 0** | Kestrel + Edge、签名 JWT、真实 HTTP/SSE/SignalR、独立 SQLite       |
| 前端浏览器           | **6 组通过**             | 设置、预览、事件去重、旧响应隔离、草稿、移动端与键盘交互           |
| C# 空白格式整理      | 已执行                   | 本轮改动的生产及测试源码                                           |

后端证据：`artifacts/tests/review.trx`。真实宿主浏览器证据：`artifacts/browser/result.json` 及对应截图和日志。前端浏览器的协商中止日志来自切换页面时主动停止测试连接，脚本报告无浏览器运行异常。

## 本轮关键回归

- 管理员白名单默认拒绝，普通登录账号和普通客服无法修改管理配置或导出全部会话。
- 成员移除与认领交错时重新检查，未结案邮件工单阻止移除负责人。
- 预览和保存统一拒绝无效草稿；排除词约束关键词、模型和默认降级。
- 超过 100 条不可见历史工单后仍能分页读取待办；联系信息批量查询，提醒不统计已结案表单。
- 1001 条通知和系统任务下先过滤再限量；普通访客不能恢复系统死信。
- 停用路由后仍可重放成功请求；拒绝建议不访问模型或依赖客服路由。
- 用户中心临时故障后订阅恢复、真实撤权移除、迟到续租不重建旧连接。
- 同账号实时投递去重、不同账号受限并行复核；协商与传输使用同一票据。
- 已结束接待恢复人工历史，超过两页积压消息完整补读，排队中的补读合并且保留最小水位。
- AI 后台转人工通过既有会话订阅刷新；旧快照不能覆盖新状态。
- 邮件列表翻页不废弃详情，回复草稿保留；共享 Hub 不重复启动，离开页面取消重连。
- Quartz 权限、管理操作、SQLite 重启恢复和中英文页面；无效任务及触发器名称返回 400。

真实宿主浏览器的六组流程覆盖调试入口跳转、真实 SSE、客服认领及聊天、React 历史恢复及 SignalR 握手、邮件工单和 Quartz 管理页面。前端浏览器另覆盖预览去重、设置冲突草稿、移动端导航、动态组推送编辑和邮件回复草稿。

## 复现命令

```powershell
dotnet build AI.Customer.Service.sln --no-restore --disable-build-servers -m:1
dotnet test tests/AI.Customer.Service.Tests/AI.Customer.Service.Tests.csproj --no-build --no-restore --logger "trx;LogFileName=review.trx" --results-directory artifacts/tests
npm --prefix frontend test
npm --prefix frontend run lint
$env:PLAYWRIGHT_CHANNEL = 'msedge'
node tests/browser/run.mjs
node tests/browser/frontend.mjs
```

## 尚需部署环境验证

本轮没有连接生产用户中心、OIDC、模型供应商、邮件网关或企微，未向真实账号发送通知。浏览器测试使用外部服务替身；真实宿主验证仍经过 API 身份检查。

尚未验证真实 Redis/RabbitMQ 多实例负载、跨节点撤权与断线恢复，以及 MySQL、Kingbase 的并发和锁等待。本轮修改包含 Redis 条件事务，但自动化回归使用内存连接目录，不能替代实际 Redis 验收。后台转人工事件的浏览器渲染由前端替身验证；真实 RabbitMQ Outbox 全链路需要部署联调。

本轮没有重新构建 Docker 镜像或更新现有容器。C# 注释和职责说明已按本项目规范整理；本地构建产物、测试日志和临时数据库均不进入 Git。
