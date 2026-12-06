---
goal: 分阶段将人工实时通道迁移到 SignalR，并以 Quartz.NET 和本地 SQLite 管理后台定时任务
version: 1.0
date_created: 2026-12-03
last_updated: 2026-12-03
status: 'Completed'
tags: [feature, architecture, migration, realtime, scheduler, dashboard]
---

# Introduction

![Status: Completed](https://img.shields.io/badge/status-Completed-brightgreen)

本文同时记录 AI.Customer.Service 的设计约束和实施状态。SignalR、Quartz.NET SQLite 与 Web 内嵌中英文 Dashboard 的实现和自动化验证已完成：.NET 89 项、React 14 项、完整浏览器回归 5 组流程、Dashboard 独立浏览器回归及数据库迁移契约检查均通过。RabbitMQ 4.4.1 发布确认、延迟重试与死信已通过真实服务联调；Redis 8.10.3 Backplane 已在两个独立 Web 实例间验证授权连接和带 eventId 的跨实例事件投递，前端按 eventId 去重重复刷新。AI 回复继续使用现有 SSE；人工聊天、客服队列和跟进状态切换到 SignalR。Quartz.NET 使用锁定的稳定版和本地 SQLite 持久化；管理页由 Web 项目编译并承载，不进入 React 前端项目。

## 1. Requirements & Constraints

- REQ-001：人工访客会话、客服队列、客服当前会话及跟进状态使用 SignalR；AI 流式回复继续使用现有 SSE 接口。
- REQ-002：采用直接切换，不实现旧 WebSocket 与 SignalR 双跑、协议兼容层或旧客户端回退开关；前后端按同一发布窗口升级。
- REQ-003：RabbitMQ 服务端最低版本为 4.4；RabbitMQ 承担可靠实时业务事件传递，客户端实时通知不直接替代数据库持久消息。
- REQ-004：Redis 服务端版本为 8.10；Redis 只用于 SignalR 多实例 Backplane，不作为消息事实来源。
- REQ-005：不使用 Azure SignalR。
- REQ-006：Quartz.NET 使用实施时 NuGet 上最新稳定版，锁定确切依赖版本，不使用预览版。
- REQ-007：Quartz 使用 ADO JobStore 和本地 SQLite 文件持久化。SQLite 文件必须位于持久卷或持久目录，不能放在容器临时文件系统。
- REQ-008：本地 SQLite JobStore 只由一个 Quartz Scheduler 实例打开和调度。若 Web/API 多实例部署，使用单一 Scheduler Owner；Redis Backplane 不提供 Quartz 集群协调。
- REQ-009：将三个现有轮询 Worker 的调度循环迁入 Quartz：ReliableTaskWorker、SurveyRecoveryWorker、AutoCloseWorker。业务处理器、数据库租约、重试规则、幂等规则及事务边界保留。
- REQ-010：RabbitMQ 实时事件消费者是常驻消息消费者，使用 BackgroundService；不得用 Quartz 定时轮询 RabbitMQ。
- REQ-011：Quartz 管理 Dashboard 完全位于 AI.Customer.Service.Web 项目，以编译进 Web 程序的 Razor Page/CSHTML 实现；不在 frontend 项目添加页面或依赖。
- REQ-012：Dashboard 默认简体中文，支持中文与英文即时切换，并保存用户语言选择。
- REQ-013：Dashboard 提供调度器状态、Job/Trigger 查询与详情、搜索筛选、暂停/恢复、立即触发、Trigger 新建/修改/删除、受控 Job 删除和执行历史查询。
- REQ-014：Dashboard 同时支持 Scheduler/Job/Trigger 的暂停与恢复、Job 手动触发、Trigger 创建/查看/修改/暂停/恢复/删除、Job 删除、Cron 和 Simple Trigger、时区及 misfire 策略查看/编辑、Calendar 查看/创建/修改/删除、正在执行列表和分页执行历史。
- REQ-015：Dashboard 新建或修改计划必须校验 Cron 表达式、时区、重复间隔和次数；Simple Trigger 间隔范围为 1 秒至 365 天，拒绝未经注册的 Job 类型和任意 JobDataMap。
- REQ-016：执行历史记录开始、结束、耗时、终态、JobKey、TriggerKey 和脱敏错误类型；进程异常退出留下的 RUNNING 记录在 Scheduler Owner 下次启动时标记为 INTERRUPTED。
- SEC-001：Dashboard 管理 API 必须要求现有 JWT 身份，并校验 Quartz:Dashboard:AllowedAccountIds 白名单；白名单为空时拒绝所有管理操作。不能仅因用户已登录或能打开 Razor 页面就允许管理。
- SEC-002：访客和客服使用分离的 Hub 端点及授权规则。Hub 组名由服务端生成；客户端不能提交任意组名。加入每个会话、队列或跟进组前必须核验当前凭据和业务权限。SignalR 组只用于路由，不视为持续授权凭据；会话改派或外部账号权限撤销后必须撤销旧连接的组订阅。
- SEC-003：访客先通过受保护的 HTTP 凭据交换端点，用现有会话凭据换取短时、限目标会话和专用 audience 的 Hub 凭据；访客和客服 Hub 均启用连接令牌过期时关闭连接，并在重新连接时重新授权。客服连接复用现有 JWT，并仅在 Hub 路径接受 SignalR WebSocket 所需的 access_token 查询参数。Hub URL 的 access_token 查询值必须从应用、代理和访问日志中排除或脱敏。
- SEC-004：实时通知只携带经当前授权确定的最小元数据。敏感事件必须按发布时的当前业务归属解析接收连接，并投递给当前授权的 connection ID；不能把历史 SignalR 组成员资格当成接收授权。改派后的旧客服不能收到该会话事件；不得向无权连接发送另一会话的消息序号或会话 ID。消息正文仍通过现有授权 HTTP API 读取；Dashboard 不展示 JobDataMap 中的密钥或其他敏感值。
- SEC-005：Quartz Dashboard 页和管理 API 使用现有 OIDC 登录及 JWT Bearer，不使用 Cookie 作为管理 API 凭据。所有管理 API 必须验证 accountId 白名单；未登录返回 401，登录但不在白名单返回 403。
- CON-001：实时 Outbox 记录必须和业务消息/状态写入位于同一个业务数据库事务；Quartz SQLite 是独立的调度存储，不作为业务 Outbox 或聊天记录数据库。
- CON-002：RabbitMQ Outbox 发布确认后才标记 Outbox 完成；消费者采用手动确认及可重试队列，整体按至少一次处理，事件由 eventId 或业务序号去重。
- CON-003：客户端重连后必须重新加入服务端授权的组，并使用现有 afterSeq/授权读取 API 补齐离线期间的持久消息；不能把 SignalR 推送当作唯一送达保证。
- CON-004：不在本方案或实现中重新引入 TenantId、TopOrgId。
- CON-005：SQLite JobStore 只有一个 Scheduler Owner 进程可以打开和调度。多 Web 实例部署时，Dashboard 管理 API 与页面必须路由到 Scheduler Owner；非 Owner 实例不得创建 Scheduler、打开 JobStore 或执行 Dashboard 管理操作。
- CON-006：Visitor Hub 凭据使用独立的 Realtime:VisitorTicketSigningKey 或等价的受保护服务端签名密钥，密钥长度至少 32 字节，不复用 OIDC 客户端密钥或公开配置。
- GUD-001：新 C# 公共成员和实现成员遵循仓库 AGENTS.md 的中文 XML 文档注释规则；不使用 inheritdoc 或占位注释。
- GUD-002：Dashboard 的交互和视觉资产留在 Web 项目；提供键盘可操作控件、明确操作反馈、危险操作二次确认和窄屏布局。
- PAT-001：SignalR 事件路径为业务事务及 Outbox → RabbitMQ 4.4+ → 实时消费者 → IHubContext → Redis 8.10 Backplane → 客户端。
- PAT-002：Quartz Job 保持薄层，只创建作用域并调用已有 Service/Processor；业务决策不得复制到 Job 或 Dashboard Controller。
- PAT-003：Hub 组只负责消息路由，权限变化时由 Redis 中的连接订阅索引定位旧连接并撤销组成员资格；连接至少每 60 秒重新核验，Redis 订阅索引包含实例标识、连接 ID、主体、会话范围和到期时间并设置 TTL。
- PAT-004：Scheduler Owner 是唯一打开本地 Quartz SQLite 的 Web 实例。Dashboard 请求经反向代理路由到该实例；Owner 不可用时管理 API 返回明确的 503，不得由其他实例临时抢开 SQLite 文件。

## 2. Implementation Steps

### Implementation Phase 1

- GOAL-001: 完成 SignalR 直接切换，替换人工实时场景的原生 WebSocket，并建立通过 RabbitMQ 与 Redis 发布实时通知的可靠路径。本阶段是后续 Quartz 工作的前置条件。

| Task | Description | Completed | Date |
|------|-------------|-----------|------|
| TASK-001 | 在 Domain/Infrastructure 中增加实时 Outbox 模型、仓储和业务数据库映射，使用当前消息与会话状态事务写入；更新 data/sql/sqlite、data/sql/mysql、data/sql/kingbase 的增量脚本及 docs/schema.md。Outbox 不写入 Quartz SQLite。 | 是 | 2026-12-03 |
| TASK-002 | 在 Infrastructure 增加 RabbitMQ 4.4+ 发布端，配置持久交换机/队列、publisher confirm、手动 ack、重试与死信；增加 Outbox Relay 和常驻实时事件消费者。消费成功后经 IHubContext 发布 typed event，消费失败不得 ack 丢弃。 | 是 | 2026-12-03 |
| TASK-003 | 在 Web 项目注册 SignalR、配置 Redis 8.10 Backplane，并新增客服 Hub 与访客 Hub。增加受保护的访客凭据交换端点，校验现有会话凭据后签发专用 audience、短时且限 conversation_id 的 Hub 凭据。客服 Hub 使用 JWT。对两个 Hub 启用 CloseOnAuthenticationExpiration。所有订阅方法先核验权限后加入服务端命名组，并将连接、实例、主体、范围和 TTL 写入 Redis 订阅索引；按固定心跳续租，断开时清理索引；日志过滤 access_token 查询值。 | 是 | 2026-12-03 |
| TASK-004 | 定义人工消息、队列、当前会话和跟进的 SignalR 事件契约。每条敏感事件按发布时的当前业务归属解析有效订阅，并经 IHubContext.Clients.Clients(connectionIds) 只发送给当前授权连接；不得只向可能残留旧成员的会话组广播。事件只发接收者可见的 eventId 等最小元数据；队列/跟进事件不得泄露未授权会话 ID。前端按 eventId 去重重复刷新并调用已有授权 HTTP API 获取持久业务数据。权限变化事件通过 Redis 订阅索引撤销旧连接组成员资格；连接至少每 60 秒重验一次，访客 Hub 凭据到期时撤销订阅。 | 是 | 2026-12-03 |
| TASK-005 | 在 frontend/src/features/visitor/VisitorPage.tsx 建立访客 Hub 连接、自动重连、重连后重订阅和 afterSeq 补读；保留 AI SSE 行为与接口不变。 | 是 | 2026-12-03 |
| TASK-006 | 在 frontend/src/features/agent-inbox/AgentInboxPage.tsx 与 frontend/src/features/followups/FollowupsPage.tsx 共用客服端 Hub 连接，统一订阅队列、当前会话和跟进更新；移除重复的 WS 连接和轮询刷新逻辑。 | 是 | 2026-12-03 |
| TASK-007 | 在 src/AI.Customer.Service.Web/Program.cs 删除旧 WebSocket 路由及不再使用的 WebSocket 配置；删除 RealtimeEndpoint.cs 和 RealtimeConnectionLimiter.cs；保留消息 HTTP 命令、clientMsgId 幂等及 afterSeq 补读接口。此任务只在新客户端和 Hub 验收通过后执行。 | 是 | 2026-12-03 |
| TASK-008 | 扩展 tests/AI.Customer.Service.Tests，覆盖访客票据有效期/范围、缺少签名密钥时启动失败、Hub 握手、旧路由移除、客服外部账号撤销后的订阅清理、Outbox 事务回滚与发布重试；浏览器回归覆盖 SignalR 重连后补读和 AI SSE。RabbitMQ/Redis 最低版本校验、真实 RabbitMQ 发布确认/重试/死信和 Redis 双 Web 实例 Backplane 均已验证。 | 是 | 2026-12-03 |

**Phase 1 exit criteria**：实现已完成，旧 WS 路由已移除，前端与 SSE 自动化回归通过；RabbitMQ 发布确认、延迟重试/死信、Redis 连接索引及跨实例 SignalR 事件投递均已验证，阶段验收关闭。

### Implementation Phase 2

- GOAL-002: 在 Phase 1 完成后，将三个周期扫描 Worker 改由 Quartz.NET 调度，并将 JobStore 持久化到本地 SQLite。不得提前删除业务处理器或 ReliableTask 持久状态机。

| Task | Description | Completed | Date |
|------|-------------|-----------|------|
| TASK-009 | 在 src/AI.Customer.Service.Web/AI.Customer.Service.Web.csproj 添加实施时最新稳定版 Quartz.NET DI/Hosting、SQLite ADO JobStore 与序列化依赖，并锁定确切版本。增加 Quartz 本地连接配置，默认数据库路径为 data/runtime/quartz-v2.db；将与锁定 Quartz 版本匹配的官方 SQLite schema 作为受版本管理的资源，首次启动事务性初始化并对升级执行版本化迁移，启动时验证 schema。开发阶段不迁移旧 Job 类型记录，旧 quartz.db 保留不动。 | 是 | 2026-12-03 |
| TASK-010 | 在 src/AI.Customer.Service.Service/Workers 中新增 ReliableTaskDispatchJob，每 5 秒调用 ReliableTaskProcessor.RunOnceAsync。保留 ReliableTask 数据表、原子领取、30 秒租约、5/10/20/40 秒退避、五次死信及人工重试行为。 | 是 | 2026-12-03 |
| TASK-011 | 新增 SurveyRecoveryJob，每 10 秒读取最多 100 个 SurveyCandidatesAsync 候选并调用 SurveyService.EvaluateAsync；保留现有资格判定、事务和已检查轮次标记。 | 是 | 2026-12-03 |
| TASK-012 | 新增 AutoCloseJob，每 5 秒读取最多 100 个 AutoCloseCandidatesAsync 候选并调用 ReceptionService.AutoCloseAsync；保留服务内截止时间和 ACTIVE 状态复核。 | 是 | 2026-12-03 |
| TASK-013 | 使用 JobKey 固定身份、禁止同一 JobDetail 并发、每次执行创建 DI scope；扫描任务设置合并/跳过错过触发的 misfire 策略，避免停机后补跑一串过期扫描。Job 只调用 Service/Processor，不承载业务规则。 | 是 | 2026-12-03 |
| TASK-014 | 用 Quartz 预注册三个内置扫描 Job 和默认 Trigger；启动时只在缺少 Job/Trigger 时初始化，不覆盖管理员通过 Dashboard 保存的计划。定义删除内置 Job 后的持久禁用/恢复策略，避免应用重启时意外重建已删除配置。 | 是 | 2026-12-03 |
| TASK-015 | 在 src/AI.Customer.Service.Web/Program.cs 移除 ReliableTaskWorker、SurveyRecoveryWorker、AutoCloseWorker 的 AddHostedService 注册，并注册 Quartz Scheduler Owner。测试宿主配置独立临时 Quartz SQLite 路径，不得读写开发者本地 data/runtime 数据。 | 是 | 2026-12-03 |
| TASK-016 | 增加隔离 SQLite 测试，验证 Quartz 表初始化、Scheduler 重启后 Job/Trigger 状态保留、管理员调度修改不被启动初始化覆盖、同 Job 不重叠、misfire 不造成扫描风暴以及 Job 异常不终止后续调度。已验证隔离库、重启持久化、并发禁用配置、内置 Job 删除/恢复、失败记录脱敏及失败后继续执行；另以隔离 Quartz Scheduler 运行逾期 Simple Trigger，验证 NextWithRemainingCount 不连续补跑错过周期。 | 是 | 2026-12-03 |

**Phase 2 exit criteria**：三个旧 Worker HostedService 注册已移除，隔离 SQLite 重启后任务计划及内置任务禁用状态保留，Quartz Owner 独占锁生效；misfire 跳过过期周期和 Job 异常后继续调度专项测试通过。

### Implementation Phase 3

- GOAL-003: 在 Web 项目内提供安全、可操作、持久化的 Quartz Dashboard，支持中文默认界面及英文切换；不新增 React 页面。

| Task | Description | Completed | Date |
|------|-------------|-----------|------|
| TASK-017 | 在 src/AI.Customer.Service.Web/Pages/Quartz/Index.cshtml 建立固定路由 /quartz 的编译进 Web 程序 Razor Dashboard 壳页，并在 Program.cs 注册/映射 Razor Pages。提供明确的登录按钮，复用 wwwroot/auth/js/auth-loader.js 和 auth.js 获取现有 OIDC JWT；管理数据只能通过受保护 API 查询，页面本身不直接输出 Scheduler 数据。 | 是 | 2026-12-03 |
| TASK-018 | 新增 Quartz:Dashboard:AllowedAccountIds 配置和管理 API 授权检查。GET/POST 管理 API 必须验证 JWT accountId 并匹配白名单；空白名单拒绝访问。配置示例加入 config/appsettings.Local.example.json 与 docs/configuration.md。 | 是 | 2026-12-03 |
| TASK-019 | 新增 Quartz Dashboard API，提供 Scheduler 概况、Job/Trigger/Calendar 列表和详情、执行中任务、按关键字/状态过滤及分页执行历史；支持暂停/恢复 Scheduler、Job、Trigger，Job 立即触发，Trigger 创建/修改/删除与 reschedule，Job 删除，Calendar CRUD。Cron Trigger 必须显式保存时区和 misfire 策略；Simple Trigger 间隔范围为 1 秒至 365 天。新建 Job 仅允许选择已注册的内置 Job 类型，不接受任意 .NET 类型名或任意 JobDataMap。 | 是 | 2026-12-03 |
| TASK-020 | 增加 Job Listener 与独立执行历史存储，记录开始/完成时间、终态、耗时、JobKey、TriggerKey 和脱敏错误类型；历史表位于 Quartz 本地 SQLite，增加保留期清理。Owner 启动时将遗留 RUNNING 记录标为 INTERRUPTED。Dashboard 不显示异常载荷、访问令牌、JobDataMap 敏感值。 | 是 | 2026-12-03 |
| TASK-021 | 在 Razor 页面及同 Web 项目的 wwwroot/quartz 资产中实现桌面/窄屏管理界面：调度器健康卡片、Job/Trigger/Calendar 查询和编辑、搜索筛选、运行中任务、分页执行历史、暂停/恢复、立即触发、危险操作确认和成功/失败反馈。编辑计划时显示时区和 misfire 行为。 | 是 | 2026-12-03 |
| TASK-022 | 实现 zh-CN 与 en 语言字典，默认 zh-CN，提供可见语言切换按钮并持久化到 localStorage。所有静态 UI 文案、表头、状态、空态、确认框、通知和错误提示都必须有两种语言。 | 是 | 2026-12-03 |
| TASK-023 | 在 tests/AI.Customer.Service.Tests 中验证 Dashboard 未登录返回 401、非白名单账号返回 403、白名单账号可查询和执行允许的操作；测试无效 Cron/时区、Simple Trigger 间隔小于 1 秒或大于 365 天、Calendar CRUD、危险删除确认 API、只允许注册 Job 类型、Owner 外实例拒绝操作及历史记录脱敏。已覆盖权限、计划校验、Calendar CRUD、重启持久化、内置 Job 禁用/恢复、执行历史脱敏、Job/Trigger 状态筛选、创建/详情/暂停/恢复/立即触发/修改/删除及确认约束；独立浏览器回归验证中英文切换、筛选和窄屏操作。 | 是 | 2026-12-03 |

**Phase 3 exit criteria**：Dashboard 由 Web 程序提供，API/持久化管理操作、异常历史正文脱敏、Job/Trigger 状态筛选及中英文窄屏浏览器流程均已验证，阶段验收完成。

### Implementation Phase 4

- GOAL-004: 完成配置、部署约束与端到端回归，确保 SignalR、RabbitMQ、Redis、Quartz 和 Dashboard 的职责及运行边界清晰。

| Task | Description | Completed | Date |
|------|-------------|-----------|------|
| TASK-024 | 更新 Dockerfile、部署说明和 docs/configuration.md，声明 Redis 8.10、RabbitMQ 4.4+、Quartz SQLite 文件路径/持久卷、Dashboard 管理账号白名单及 RabbitMQ 重试/DLQ 配置；不添加 Azure SignalR 配置。 | 是 | 2026-12-03 |
| TASK-025 | 明确 Quartz Scheduler Owner 部署形态：当前采用单 Scheduler Owner；若 Web/API 横向扩展，只有 Owner 启动 Scheduler 并打开 SQLite。反向代理将 /quartz 与 /api/quartz 管理路由固定转发到 Owner；非 Owner 对管理 API 返回 503。为 Quartz SQLite 数据目录定义备份、锁文件与单进程约束。 | 是 | 2026-12-03 |
| TASK-026 | 执行 dotnet test、前端浏览器测试及 SignalR/RabbitMQ/Redis/Quartz 集成验证；确认旧 WS URL 返回不可用、SSE 正常、业务消息补读正常、重复 eventId 去重、Scheduler 重启恢复、Dashboard 权限完整。已通过 89 项 .NET 测试、14 项 React 单元测试、前端构建/lint、5 组完整浏览器流程、独立 Dashboard 状态筛选/中英文/窄屏浏览器流程及 SQLite/MySQL/Kingbase 迁移契约检查；RabbitMQ 4.4.1 发布确认、延迟重试/死信与 Redis 8.10.3 双 Web 实例 Backplane 已通过真实服务联调。 | 是 | 2026-12-03 |

**Phase 4 exit criteria**：部署说明、SQLite 持久卷及 Owner 路由约束已记录；无旧 WS 兼容路径、Azure SignalR 代码或前端 React Dashboard。RabbitMQ/Redis 实际最低版本、发布确认、消费重试/死信和多实例 Backplane 均已联调，阶段验收关闭。

## 3. Alternatives

- ALT-001：保留 WebSocket 与 SignalR 并行一段时间。未选择，因为用户明确要求开发阶段不考虑向后兼容，且双协议会保留两套认证、重连和监控逻辑。
- ALT-002：把 AI SSE 也迁移到 SignalR。未选择，因为现有 SSE 已承担模型增量输出；本次只替换已有人工实时 WS，避免扩大改造范围。
- ALT-003：用 Redis 取代 RabbitMQ 作为业务事件队列。未选择，因为 Redis Backplane 的职责是转发 SignalR 事件，不承担本方案所需的 Outbox 确认、消费重试与死信语义。
- ALT-004：让每个 Web 实例各自使用本地 Quartz SQLite。未选择，因为各自 JobStore 不共享触发器状态，会重复执行调度；SQLite 不作为 Quartz 多实例集群存储。
- ALT-005：使用内存 Scheduler 或 Quartz 定时器替代 ReliableTask 表。未选择，因为现有业务任务需要持久租约、幂等键、退避、死信与人工恢复；Quartz 只调度扫描，不替代业务任务状态机。
- ALT-006：使用外部 Quartz Dashboard 包或 React 前端。未选择，因为用户要求 Dashboard 内嵌在 Web 项目并可用 CSHTML，且不希望在前端项目另建管理界面。
- ALT-007：Dashboard 接受所有已登录账号或仅检查页面可见性。未选择，因为已有 JWT 只证明身份，不证明其具有全局调度管理权限；管理 API 使用显式账号白名单。

## 4. Dependencies

- DEP-001：SignalR ASP.NET Core Server 和 SignalR JavaScript Client，版本与 .NET 10 兼容。
- DEP-002：Redis Server 8.10 与 ASP.NET Core SignalR Redis Backplane provider；仅多实例时启用 Backplane。
- DEP-003：RabbitMQ Server 4.4 或更高版本，以及兼容 .NET 10 的官方 RabbitMQ.Client。
- DEP-004：Outbox 仓储依赖当前业务数据库 Provider 和事务机制；Outbox 与业务写入共用事务。
- DEP-005：Quartz.NET 最新稳定版、DI/Hosting 集成、SQLite ADO JobStore 和 JSON 序列化支持；实施时统一锁定稳定包版本。
- DEP-006：Quartz SQLite 文件的持久磁盘空间、备份和单 Scheduler Owner 部署约束。
- DEP-007：现有 OIDC 登录客户端、JWT accountId 声明和新增 Quartz:Dashboard:AllowedAccountIds 部署配置。
- DEP-008：ASP.NET Core Razor Pages 编译支持；Dashboard 页面与静态资产随 AI.Customer.Service.Web 一起发布。
- DEP-009：受保护的 Realtime:VisitorTicketSigningKey 部署密钥，用于短期访客 Hub 凭据签名；不得写入仓库中的实际运行密钥。

## 5. Files

- FILE-001：src/AI.Customer.Service.Web/Program.cs — SignalR/Redis、Rabbit 消费者、Quartz Scheduler、Razor Pages 注册及旧 WS 路由移除。
- FILE-002：src/AI.Customer.Service.Web/Realtime/RealtimeEndpoint.cs — 已删除的原生 WS 入口，原路由不再提供。
- FILE-003：src/AI.Customer.Service.Web/Realtime/RealtimeConnectionLimiter.cs — 已删除的旧 WS 连接限制器。
- FILE-004：src/AI.Customer.Service.Web/Realtime/AgentRealtimeHub.cs、VisitorRealtimeHub.cs、RealtimeTicketController.cs、RealtimeSubscriptionRegistry.cs 及实时事件 DTO — 新 Hub、短期访客票据交换、Redis 连接订阅索引和客户端事件契约。
- FILE-005：src/AI.Customer.Service.Domain/Models/RealtimeOutbox.cs、src/AI.Customer.Service.Domain/Ports/Repositories.cs — Outbox 实体与端口。
- FILE-006：src/AI.Customer.Service.Infrastructure/Persistence/CustomerServiceDbContext.cs、OrmRepositories.cs、data/sql/sqlite、data/sql/mysql、data/sql/kingbase — Outbox 持久化及数据库增量脚本。
- FILE-007：src/AI.Customer.Service.Infrastructure/Adapters/RabbitMqRealtimeClient.cs、Configuration/RealtimeBrokerOptions.cs — Outbox 到 RabbitMQ 发布确认、持久拓扑、重试与死信配置。
- FILE-008：src/AI.Customer.Service.Infrastructure/Persistence/OrmUnitOfWork.cs — 在业务事务提交前按会话和队列聚合变化登记刷新 Outbox；业务服务保留原有规则。
- FILE-009：src/AI.Customer.Service.Service/Workers/ReliableTaskWorker.cs、SurveyRecoveryWorker.cs、AutoCloseWorker.cs — 已删除的旧轮询宿主，由 QuartzJobs.cs 中的薄 Job 适配器取代。
- FILE-010：src/AI.Customer.Service.Service/Workers/QuartzJobs.cs — 调用现有 Service/Processor 的薄 Quartz Job 实现。
- FILE-011：src/AI.Customer.Service.Web/Pages/Quartz/Index.cshtml、Index.cshtml.cs — 编译进 Web 程序的 Dashboard 页面。
- FILE-012：src/AI.Customer.Service.Web/Controllers/QuartzDashboardController.cs、Quartz/QuartzRuntimeOptions.cs、QuartzDashboardAccessFilter.cs — 管理操作、白名单授权及 Scheduler Owner 检查。
- FILE-013：src/AI.Customer.Service.Web/wwwroot/quartz — Dashboard 同 Web 项目静态样式与脚本，不进入 frontend。
- FILE-014：src/AI.Customer.Service.Web/appsettings.json、config/appsettings.Local.example.json、Dockerfile、docs/configuration.md — Redis/RabbitMQ/Quartz/Dashboard 部署配置与说明；Dockerfile 将 /app/data/runtime 声明为持久卷。
- FILE-015：frontend/src/features/visitor/VisitorPage.tsx、frontend/src/features/agent-inbox/AgentInboxPage.tsx、frontend/src/features/followups/FollowupsPage.tsx — SignalR 客户端迁移；不新增 Dashboard React 页面。
- FILE-016：tests/AI.Customer.Service.Tests 和 tests/browser/frontend.mjs — Hub 安全、Outbox、Quartz、Dashboard 及浏览器回归。

## 6. Testing

- TEST-001：Hub 认证测试：缺少凭据、过期 JWT、过期访客 Hub 票据均不能连接；访客无法加入其他会话组；改派后旧客服连接立即撤组；外部账号权限撤销后 60 秒内撤组；过期或丢失 Redis 订阅索引不得继续收到敏感事件。
- TEST-002：消息可靠性测试：业务事务回滚时不产生可消费 Outbox；提交后 Outbox 可重试发布；RabbitMQ 重复投递不重复创建消息；通知丢失后 afterSeq 可补齐。
- TEST-003：SignalR 客户端测试：自动重连后重新授权订阅并补读；队列/跟进同一客服页面共用 Hub 连接；AI SSE 流式请求未改变。
- TEST-004：Quartz 持久化测试：新建隔离 SQLite JobStore、启动 Scheduler、写入 Job/Trigger、停止并重新启动后验证计划和管理状态仍存在。
- TEST-005：Quartz 执行测试：三个 Job 调用现有 Service/Processor；同一 JobDetail 不并发；扫描批次上限为 100；异常和取消行为有界；错过的轮询触发不会形成补跑风暴。
- TEST-006：Dashboard 权限测试：匿名为 401、JWT 账号不在白名单为 403、白名单账号成功；空白名单始终拒绝管理操作。
- TEST-007：Dashboard API 测试：验证 Scheduler/Job/Trigger/Calendar 状态和管理、暂停/恢复、立即触发、Cron/时区/misfire/间隔校验、删除约束、执行历史分页/保留/中断标记和敏感字段脱敏。
- TEST-008：Dashboard 浏览器测试：默认中文、切换英文、刷新后保持所选语言；键盘操作、窄屏布局、确认弹窗、错误反馈和登录状态均可验证。
- TEST-009：部署回归：Redis 仅承担 SignalR Backplane；RabbitMQ 使用 4.4+；Quartz SQLite 文件来自持久目录且只有一个 Scheduler Owner；不需要 Azure SignalR 或 frontend Dashboard 构建产物。

## 7. Risks & Assumptions

- RISK-001：本地 SQLite JobStore 不支持多个独立 Scheduler 实例共享调度状态。多实例部署必须明确唯一 Scheduler Owner，并确保 Dashboard 命令路由到 Owner；若未来要求多 Scheduler 高可用，需要重新评估共享数据库 JobStore，而不是同时启动多个本地 SQLite Scheduler。
- RISK-002：Outbox/RabbitMQ/SignalR 是至少一次而非客户端恰好一次送达。所有实时事件必须带稳定 eventId 或单调序号，持久消息仍通过业务 API 去重补读。
- RISK-003：Outbox 必须落在各业务数据库 Provider 的可靠事务范围内。若某 Provider 缺少合适的条件更新/锁语义，必须在对应 Repository 中实现原子领取，不能用跨库事务假设。
- RISK-004：RabbitMQ 消费者调用 IHubContext 成功不表示每个客户端已收到；断线恢复依赖授权 API 的消息序号补读。
- RISK-005：Quartz JobStore 与执行历史共用本地 SQLite 时需要短事务、忙等待配置和历史保留清理，避免历史写入阻塞 Scheduler 表操作。
- RISK-006：Quartz Dashboard 管理操作权限由运维配置的账号白名单提供。发布前必须提供至少一个合法管理员 accountId；配置为空时 Dashboard 可加载登录壳页，但数据与操作 API 均拒绝访问。
- RISK-007：SignalR 组不会自动跟随业务权限变化而撤销成员资格。实现必须维护有 TTL 的 Redis 连接订阅索引，并在改派/权限变化时撤组；如果索引不可用，相关推送应失败关闭，客户端可通过授权 API 补读。
- RISK-008：Quartz 执行历史不是 Quartz JobStore 的原子运行日志；进程崩溃可能留下未完成记录。启动恢复将其标记为 INTERRUPTED，不能把它误报为成功或普通失败。
- ASSUMPTION-001：现有人工消息 HTTP API、clientMsgId 幂等键和 afterSeq 补读继续作为持久消息读写协议。
- ASSUMPTION-002：现有 Service 层对自动结单、调查资格评估和 ReliableTask 领取具有业务事务边界；Quartz 迁移只替换调度循环。
- ASSUMPTION-003：RabbitMQ、Redis 与 Quartz 的代码和部署配置已加入；本轮验证环境没有运行中的 RabbitMQ 或 Redis 服务，真实 broker/backplane 联调仍待完成。
- ASSUMPTION-004：SignalR 阶段先于 Quartz 阶段；Quartz Dashboard 在 Quartz JobStore 和 Job 注册完成后开发。

## 8. Related Specifications / Further Reading

- 仓库注释规则：AGENTS.md。
- 原人工实时入口（已删除）：src/AI.Customer.Service.Web/Realtime/RealtimeEndpoint.cs；当前入口为 Realtime/AgentRealtimeHub.cs 与 VisitorRealtimeHub.cs。
- 当前实时客户端：frontend/src/features/visitor/VisitorPage.tsx、frontend/src/features/agent-inbox/AgentInboxPage.tsx、frontend/src/features/followups/FollowupsPage.tsx。
- 原轮询 Worker（已删除）：src/AI.Customer.Service.Service/Workers/ReliableTaskWorker.cs、SurveyRecoveryWorker.cs、AutoCloseWorker.cs；当前调度适配器为 Workers/QuartzJobs.cs。
- 当前可靠任务状态机：src/AI.Customer.Service.Service/ReliableTaskProcessor.cs、src/AI.Customer.Service.Domain/Models/ReliableTask.cs。
- 当前数据库配置与表说明：docs/configuration.md、docs/schema.md。
- SignalR ASP.NET Core 官方文档：https://learn.microsoft.com/aspnet/core/signalr/introduction。
- ASP.NET Core SignalR Redis Backplane 官方文档：https://learn.microsoft.com/aspnet/core/signalr/scale。
- Quartz.NET 官方文档：https://www.quartz-scheduler.net/documentation/。
- RabbitMQ .NET Client 官方文档：https://www.rabbitmq.com/client-libraries/dotnet-api-guide。
