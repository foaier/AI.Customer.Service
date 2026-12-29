# 配置与对接

配置按 `appsettings.json`、环境对应 appsettings、本机 `appsettings.Local.json`、环境变量依次覆盖。环境变量以双下划线表示层级，例如 `Model__ApiKey`。所有密钥只在服务端注入，不进入前端配置、日志或数据库任务。

业务时间使用服务器本地时间，等同于 `DateTime.Now`；数据库保存本地时分秒，接口、实时消息和导出携带本地时区偏移。Docker 默认 `TZ=Asia/Shanghai`，其他部署跟随操作系统时区。营业日历的 `Zone` 仅决定营业时段，计算出的期限仍使用服务器本地时间。

## 认证和助手

| 键                                 | 默认值 / 范围                      | 作用域和缺省行为                                                                                     |
| ---------------------------------- | ---------------------------------- | ---------------------------------------------------------------------------------------------------- |
| `Authentication:Authority`         | 空；OIDC HTTP(S) 地址，生产 HTTPS  | 全应用；有值时加载发现文档和签名密钥，浏览器用于统一登录                                             |
| `Authentication:Issuer`            | 空；精确 JWT issuer                | 全应用；本地签名校验时必填，必须与登录平台一致                                                       |
| `Authentication:Audience`          | 空；精确 audience                  | 全应用；未配正确受众不能访问业务 API                                                                 |
| `Authentication:SigningKey`        | 空；可选 HS256 密钥，至少 32 字节  | 全应用；仅已有登录系统使用共享签名时配置，不用于签发新身份                                           |
| `Authentication:AccountClaim`      | `accountId`；非空声明名            | 身份解析；缺失声明拒绝，最长 128 字符                                                                |
| `Authentication:ManagerAccountIds` | 空数组                             | 客服配置、通知管理及全部会话导出的管理员账号白名单；空数组拒绝所有管理操作，账号仍需通过用户中心验证 |
| `Authentication:ClientId`          | 空；正式 OIDC 客户端 ID            | 浏览器登录；为空时显示未配置，不自动赋身份                                                           |
| `Authentication:Scope`             | `openid profile`；平台许可的 scope | 浏览器登录；不从此字段推导客服组权限                                                                 |
| `LocalAuthentication:Enabled`      | `false`；只允许 Development        | 显式开放固定账号的本地测试 JWT；生产环境启动时拒绝该配置                                             |
| `LocalAuthentication:AccountId`    | `local-test-admin`                 | 本地测试登录身份；不接受客户端传入账号                                                               |
| `Assistants:Items`                 | 空数组                             | 全应用可信注册表；未知助手拒绝，不能由请求或模型补造                                                 |
| `Assistants:Items:*:Id`            | 必填，非空 ≤128 字符               | 助手引用，全应用唯一                                                                                 |
| `Assistants:Items:*:Name`          | `智能客服`                         | 助手展示名，不参与权限                                                                               |
| `Assistants:Items:*:Language`      | `zh-CN`                            | 返回给页面的默认语言，不改变身份                                                                     |
| `AllowedHosts`                     | `*`                                | 主机过滤；部署时可限定实际服务域名                                                                   |

API 和 WebSocket 均验证 issuer、audience、签名和 exp，时钟容差为 0。生产不提供发放客服 JWT 的接口，也不信任 `X-CS-Mock-*` 头。统一登录客户端需登记实际域名的 `/auth/callback.html` 与 `/auth/silent.html`。

本地 Docker Compose 为预览工作台显式启用 Development 专用测试登录，账号固定为 `local-test-admin`，令牌有效期一小时；关闭 `LocalAuthentication:Enabled` 后端点不会映射。该测试账号不代表真实组织成员或生产身份。

普通登录账号与客服组成员均不会自动成为管理员。部署前设置 `Authentication:ManagerAccountIds`（环境变量例如 `Authentication__ManagerAccountIds__0`）；该权限与 `Quartz:Dashboard:AllowedAccountIds` 分别配置。Compose 显式将本地测试账号加入客服管理白名单，可通过 `AI_CUSTOMER_SERVICE_MANAGER_ACCOUNT_ID` 覆盖。

## 用户中心与模型

模型执行框架固定为 **Microsoft Agent Framework 1.28.0**，无需配置开关。现有 `Model:*` 键配置官方 OpenAI provider，生成、分类和工具续轮均通过框架执行，详见 [框架说明](agent-framework.md)。

| 键                         | 默认值 / 范围                       | 作用域和缺省行为                             |
| -------------------------- | ----------------------------------- | -------------------------------------------- |
| `UserCenter:BaseUrl`       | 空；受控 HTTP(S) 根地址             | 外部账号和目录；缺省时明确返回依赖不可用     |
| `UserCenter:Authorization` | 空；可选服务间认证头                | 仅发送用户中心，不持久化                     |
| `Model:BaseUrl`            | 空；OpenAI 兼容根地址，通常含 `/v1` | 文本生成与主题分类；未配置不伪造 AI 回答     |
| `Model:ApiKey`             | 空；可选 Bearer 密钥                | 只在出站 Authorization 使用                  |
| `Model:Model`              | 空；实际模型名称                    | 文本与分类共用；空值拒绝模型调用             |
| `Model:TimeoutSeconds`     | 120 秒；整数 5—240                  | 单轮流式生成；超时记录失败并登记可靠恢复任务 |
| `Model:SystemPrompt`       | 模板中的中文展会客服提示词          | 全应用；服务端控制，访客不能覆盖             |

用户中心连接超时 2 秒、请求 5 秒，禁止跟随重定向。依赖既有四个只读接口：

| 方法和路径                                 | 请求/响应关键约定                                                 |
| ------------------------------------------ | ----------------------------------------------------------------- |
| POST `/api/AccountUser/v1/Info`            | `{accountId}`；验证 returnObj 的 accountId                        |
| POST `/api/accountGroup/v1/list`           | `Search, PageIndex, PageSize, Skip`，保留 PascalCase              |
| POST `/api/accountGroup/v1/accountDetails` | `AccountGroupId, Search, PageIndex, PageSize, Skip`，先核验组归属 |

上述接口要求 `isSuccess=true` 和非空 `returnObj`。目录 pager 必须提供 pageIndex/pageSize/totalPage，游标绑定组、关键词和页大小，拒绝跨范围复用。外部账号组与本地客服组是不同事实，本地不修改用户中心数据。

唯一客服组关键词命中时直接分配；多组命中或没有命中时进行一次最多等待 5 秒的语义分类。模型置信度达到 0.75 且选中当前助手的有效候选组时采用结果，其余情况仅在默认组仍满足候选条件时使用助手默认组；排除词对关键词、模型和默认组统一生效，无可用候选或默认组被排除时返回配置冲突。`TimeoutSeconds` 覆盖本次 Agent 运行的全部工具续轮，不是每次 HTTP 单独计时。框架工具循环固定最多 4 次模型响应，最多 8 个工具调用，单工具参数最多 4000 字符；不并行执行工具。SDK 自动重试关闭，业务可靠恢复沿用已有任务机制。

每次模型响应都必须明确 stop 或 tool_calls，Agent 最终必须 stop；缺失结束、length、content_filter 或工具循环耗尽不能伪装成功。AI 输入/回答长度见接口 DTO 和领域校验，不接受模型携带身份或组信息。生成及所有工具续轮出站携带 session/turn/trace 和助手上下文；独立分类携带完整会话范围。无密钥时不发送占位 Authorization。

## 客服规则和营业日历

| 键                                         | 默认值 / 范围                       | 作用域和缺省行为                           |
| ------------------------------------------ | ----------------------------------- | ------------------------------------------ |
| `CustomerService:Capacity`                 | 5 个；整数 1—100                    | 客服跨助手总并发；不自动上线               |
| `CustomerService:ProposalTtlMinutes`       | 10 分钟；1—1440                     | 建议卡有效期，查询和确认时核验             |
| `CustomerService:SurveyTtlMinutes`         | 30 分钟；1—1440                     | 未答调查有效期，过期不计为满意             |
| `CustomerService:Calendar:CalendarVersion` | `cn-office-v1`；非空 ≤64 字符       | 部署缺省日历业务版本；修改规则必须升级版本 |
| `CustomerService:Calendar:Zone`            | `Asia/Shanghai`；合法系统/IANA 时区 | 解释本地营业时间，期限保存为本地时间       |
| `CustomerService:Calendar:Opens`           | `10:00`；HH:mm 或 HH:mm:ss          | 含开始边界，同日必须早于 closes            |
| `CustomerService:Calendar:Closes`          | `17:00`；HH:mm 或 HH:mm:ss          | 不含结束边界，不支持跨日营业区间           |
| `CustomerService:Calendar:Overrides`       | 空字典；最多 1000 项，ISO日期→布尔  | 日期覆盖优先，未覆盖时周一至周五营业       |

正式 `/configuration/calendar` 保存的日历优先于部署默认，只影响新周期；等待按首次申请时刻冻结窗口。未来最多查找三年营业日，无营业日配置拒绝。等待 T+5 兼容标记/T+10 繁忙提示、在线租约 45 秒、客户端在线心跳 15 秒、任务租约 30 秒均为当前实现固定规则，不是可由访客配置的字段。

## 数据源

| 键                          | 默认值 / 范围                                  | 作用域和缺省行为                                                   |
| --------------------------- | ---------------------------------------------- | ------------------------------------------------------------------ |
| `Database:Provider`         | `Sqlite`；Sqlite / MySql / Kingbase            | 应用唯一共享数据源；差异仅在基础设施装配                           |
| `Database:ConnectionString` | `Data Source=data/runtime/customer-service.db` | 必须是本项目独立数据库                                             |
| `Database:Initialize`       | true；布尔                                     | 只为空库自动建表；已有表不会升级，生产先执行对应建库脚本后设 false |

连接串示例（按部署环境替换占位符）：

```text
Sqlite:   Data Source=data/runtime/customer-service.db;Default Timeout=5
MySql:    Server=YOUR-HOST;Database=ai_customer_service;User=YOUR-USER;Password=YOUR-SECRET
Kingbase: Host=YOUR-HOST;Port=54321;Database=ai_customer_service;Username=YOUR-USER;Password=YOUR-SECRET
```

MySQL 使用官方 EF Provider，建议 UTF8MB4 和区分大小写的标识符排序规则，版本需 8.0.16+ 强制 CHECK。Kingbase 需目标版本支持 PostgreSQL 协议、DDL 和 Npgsql 类型；默认端口只是示例。当前已生成两种方言脚本，尚未连接对应实库运行。

所有会话事实的主键和 FK 包含 assistant_config_id；并发门闩与乐观 version 保护并发。表为物理保留，无默认删除任务；会话、邮件正文、邮箱与审计数据的保留周期由部署方设定，归档前必须保证任务终结和引用完整。各字段含义见 [字典](schema.md)。

## 可靠通知

| 键                             | 默认值 / 范围             | 作用域和缺省行为                                                 |
| ------------------------------ | ------------------------- | ---------------------------------------------------------------- |
| `Notifications:Enabled`        | false；布尔               | 消息推送总开关；关闭时跳过新企微通知登记及所有外发任务领取、发送 |
| `Notifications:Endpoint`       | 空；受控 HTTP(S) 网关     | 通知和最终邮件；空地址不发送                                     |
| `Notifications:Authorization`  | 空；可选服务间认证头      | 网关认证，不写入任务或日志                                       |
| `Notifications:EventsEnabled`  | false；布尔               | 可选 EVENT 审计转发；不影响本地接待                              |
| `Notifications:EventsEndpoint` | 空；受控 HTTP(S) 事件网关 | 开启且有地址才领取 EVENT                                         |

HTTP 网关连接 2 秒、请求 5 秒。请求含 `Idempotency-Key: eventKey` 和 traceId，JSON 包含 eventKey、kind、sessionId、episodeId、traceId、payload。网关必须持久去重并返回 `{"accepted":true}`；HTTP 200 本身不算受理。

EMAIL 为建工单通知，payload 含 ticketId/conversationId，由网关根据配置路由找到内部接收者；EMAIL_REPLY 的 payload 含服务端原邮箱、subject、content、ticketId，网关按原邮箱发给访客；INTERNAL 为兼容的旧等待提醒，HANDOFF_NOTIFY 为新申请即时群通知；EVENT 为可选业务审计。不得把缺失接收人规则当成成功发信。

企微仅允许 `https://qyapi.weixin.qq.com/cgi-bin/webhook/send`，必须返回 `errcode=0`；官方机器人不保证事件键去重，可能重复提醒。需要严格去重时使用自有持久幂等网关。任务最多自动尝试 5 次，DEAD 需工作台人工恢复；关闭通道只暂停发送，不丢任务。

设置页的“启用消息推送”保存到 `/api/customer-service/configuration/chat-notifications` 的 `enabled` 字段，默认关闭。每个动态客服组分别配置企业微信群机器人 Hook ID，组 ID 是接收方配置键；API 只返回是否已配置及掩码，不返回完整 Hook。只有部署 `Notifications:Enabled=true` 且持久配置 `enabled=true` 时，才登记新转人工企微通知并发送 EMAIL、EMAIL_REPLY、INTERNAL、HANDOFF_NOTIFY。两个开关任一关闭，已有投递任务暂停且不消耗重试次数；关闭期间不补建转人工通知，重新启用后仅继续已有任务。EVENT 转发同时受部署总开关和 `EventsEnabled` 控制；本地业务审计与系统故障转人工照常处理。通知登记时冻结组 ID、组名和接收方版本，修改接收方不会将既有通知改投到新群；管理页面可发送测试通知、检查失败记录及手动重试死信。

路由配置 `/api/customer-service/configuration` 管理动态客服组及助手路由：组可设置名称、职责、ANY/ALL 匹配词、排除词、大模型识别说明和经用户中心核验的成员；停用组用于归档并保留历史引用。每个助手显式配置可接待组和默认组。唯一明确关键词命中时直接分配，多重命中或无命中时调用一次模型，只允许从助手已启用且有成员的组中选择；排除词优先过滤全部候选，模型失败、置信度低于 0.75 或返回无效组时仅允许降级到未被排除的默认组；没有合法候选时返回冲突。设置页的未保存草稿预览与正式保存共用配置校验。移除成员时，在保存事务中复核其未结束接待和未结案邮件工单。`/api/customer-service/configuration/chat-notifications` 按 `groupHooks` 和 `clearGroupIds` 保存各动态组的通知接收方，响应额外返回只读的 `deploymentEnabled`，供设置页提示服务器是否开放推送。群通道固定使用企业微信机器人。

## 实时连接

邮件待办 `GET /api/customer-service/agents/followups` 使用 `assistantConfigId`、`page`（从 1 开始）、`size`（1—100，默认 100）查询，响应 `data` 为 `{ followups, page, size, hasMore }`。数据库先排除其他客服已认领及已结案记录，再稳定分页。React 每页显示 50 条，列表联系信息批量读取；收件箱汇总仅读取可见未结案表单摘要。动态组通知历史先按原接待组过滤，再取最近 100 条。

人工客服队列、当前会话、跟进状态和访客人工会话使用 SignalR；AI 回复继续使用现有 SSE。客服端使用 JWT，访客先通过 `/api/customer-service/realtime/visitor-ticket` 交换仅限当前会话、有效期 30—300 秒的 Hub 票据。票据签名密钥独立于 OIDC，至少 32 字节；缺失或过短时访客票据接口失败关闭。同一次协商与传输复用票据，进入重连时重新申请。访客会话初始化后即订阅变化，以便接收后台自动转人工提示；`afterSeq` 消息 API 连续补读直到末页，接待结束后仍可恢复人工记录。

| 键                                           | 默认值 / 范围                                  | 作用域和缺省行为                                                                                                                                       |
| -------------------------------------------- | ---------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `Realtime:VisitorTicket:SigningKey`          | 必须配置；UTF-8 至少 32 字节                   | 所有 Web 实例使用同一个受保护的随机密钥签发访客 Hub 凭据；不得复用 OIDC 密钥或提交运行密钥                                                             |
| `Realtime:VisitorTicket:Issuer`              | `AI.Customer.Service`                          | 访客 Hub 票据签发者，签发和验证必须一致                                                                                                                |
| `Realtime:VisitorTicket:Audience`            | `AI.Customer.Service.VisitorHub`               | 访客 Hub 专用受众，不接受 API 或客服 Hub JWT                                                                                                           |
| `Realtime:VisitorTicket:LifetimeSeconds`     | 120；30—300                                    | 访客 Hub 票据有效秒数                                                                                                                                  |
| `Realtime:Redis:Enabled`                     | false                                          | 多实例时启用 Redis Backplane 和跨实例连接授权索引；单实例可使用内存索引                                                                                |
| `Realtime:Redis:ConnectionString`            | 空；Redis 8.10 连接串                          | 启用 Redis 时必填，可包含认证和 TLS 选项；Redis ACL 用户需单独允许只读 `INFO` 命令用于启动版本检查；启动时校验所有已连接节点版本，低于 8.10 时拒绝启动 |
| `Realtime:Redis:ChannelPrefix`               | `AI.Customer.Service`                          | SignalR Backplane 通道隔离前缀                                                                                                                         |
| `Realtime:RabbitMq:Enabled`                  | false；生产环境必须为 true                     | 启动实时 Outbox Relay 和常驻 RabbitMQ 消费者；关闭时 Outbox 不会转为实时通知                                                                           |
| `Realtime:RabbitMq:HostName`                 | `localhost`                                    | RabbitMQ 4.4 或更高版本主机；连接握手后校验版本，低于 4.4 时拒绝连接                                                                                   |
| `Realtime:RabbitMq:Port`                     | 5672                                           | AMQP 端口                                                                                                                                              |
| `Realtime:RabbitMq:VirtualHost`              | `/`                                            | 独立实时事件 vhost                                                                                                                                     |
| `Realtime:RabbitMq:UserName` / `Password`    | 空                                             | RabbitMQ 服务账号；实际密码从环境变量或密钥服务注入                                                                                                    |
| `Realtime:RabbitMq:Exchange`                 | `ai.customer.service.realtime`                 | 持久事件交换机                                                                                                                                         |
| `Realtime:RabbitMq:Queue`                    | `ai.customer.service.realtime.broadcast`       | 集群共同竞争消费的持久 quorum 队列                                                                                                                     |
| `Realtime:RabbitMq:RetryQueue` / `DeadQueue` | `ai.customer.service.realtime.retry` / `.dead` | 失败事件延迟重试队列和死信队列                                                                                                                         |
| `Realtime:RabbitMq:PrefetchCount`            | 32                                             | 消费者每次预取的未确认事件数                                                                                                                           |

实时事件由业务数据库事务写入 `cs_realtime_outbox`，只含变化类型及可选助手/会话范围，不包含消息正文；Relay 等待 RabbitMQ publisher confirm 后再标记完成。对已有数据库部署分别执行 `data/sql/{sqlite,mysql,kingbase}/004_realtime_outbox.sql`；全新数据库使用包含 Outbox 的 `001_initial.sql`。生产环境必须启用 RabbitMQ，否则 Outbox 会保留待投递事件且客户端不会收到实时刷新提示。RabbitMQ 消费只发送最小刷新提示，持久消息仍由已授权 HTTP API 读取。Redis 只负责 SignalR 多实例广播和短时连接索引，不作为业务事件或聊天数据来源。用户中心临时故障时连接索引暂停投递并继续续租，复核恢复后发送补读提示；明确撤权则移除订阅。续租不会重新添加已断开或已撤销的连接。

客服 Hub 使用 `/hubs/agent`，访客 Hub 使用 `/hubs/visitor`。浏览器 WebSocket transport 会将 SignalR `access_token` 放入 Hub URL 查询参数；应用不记录该值，反向代理、网关和访问日志必须配置为排除或脱敏 `access_token`。不要对 Hub 请求启用记录完整查询字符串的 HTTP 日志。旧 `/api/customer-service/realtime/ws` 路由已移除。

助手定义支持 `AllowAnonymous`、`ExternalIdentityRequired`，默认均为 false。前者允许匿名创建，后者在新会话创建时冻结 AI 聊天前外部身份绑定要求；已有会话保持原策略。公开助手 ID 必须唯一。

## Quartz 调度与 Dashboard

| 键                                   | 默认值 / 范围               | 作用域和缺省行为                                                               |
| ------------------------------------ | --------------------------- | ------------------------------------------------------------------------------ |
| `Quartz:Owner:Enabled`               | true；布尔                  | 唯一 Scheduler Owner 设为 true；其他 Web/API 实例设为 false，不会打开 JobStore |
| `Quartz:Owner:DatabasePath`          | `data/runtime/quartz-v2.db` | 本地 Quartz ADO JobStore 和执行历史共用的 SQLite 文件，必须放在持久卷          |
| `Quartz:Owner:HistoryRetentionDays`  | 90；1—3650                  | 执行历史保留天数，启动时清理更早的终态记录                                     |
| `Quartz:Dashboard:AllowedAccountIds` | 空数组                      | 可访问管理 API 的 JWT `accountId` 白名单；空数组拒绝所有管理操作               |

Quartz Dashboard 位于 Web 程序的 `/quartz`，API 位于 `/api/quartz`。页面复用现有 OIDC 登录，管理 API 仍验证 JWT，并且必须通过 `AllowedAccountIds` 白名单；未登录返回 401，已登录但非白名单返回 403。管理功能只允许使用应用注册的三种扫描 Job，不接受任意 .NET 类型或 JobDataMap。

SQLite JobStore 使用 Quartz.NET 4.9.2 官方 schema 并在 Owner 启动时版本化初始化。**同一 SQLite 文件只允许一个 Owner 进程打开**，程序使用旁路锁文件拒绝并行 Owner；普通 Web/API 实例须设置 `Enabled=false`。SQLite 只适用于单 Owner 部署，禁止让多个容器共享该文件运行调度。多 Web 实例部署时，反向代理必须把 `/quartz` 与 `/api/quartz` 固定路由到 Owner；Owner 不可用时其它实例的管理 API 返回 503。

容器将 `/app/data/runtime` 声明为持久卷。部署时应持久化该目录中的业务数据库和 `quartz-v2.db`，并在停止 Owner、确保没有 Quartz 进程持有锁之后备份。不要把 JobStore 放入容器临时文件系统，也不要在运行期间复制 SQLite 文件。开发阶段不迁移旧 Quartz Job 类型记录；默认文件名切换为 `quartz-v2.db`，原有 `quartz.db` 保留在磁盘上。当前三个内置 Job 由 Quartz 每 5 或 10 秒调度；任务租约、退避、幂等和业务事务仍由原有业务表及 Service 处理。
