# Docker 部署进度

## 检查
- [x] 确认目标框架为 .NET 10，并检查现有多阶段 Dockerfile
- [x] 确认 React 前端会构建并随 Web 镜像发布
- [x] 确认 SQLite、Quartz SQLite、Redis 8.10 和 RabbitMQ 4.4 的运行配置

## Compose 测试环境
- [x] 添加独立 Docker Compose 测试栈
- [x] 为 SQLite、Redis 和 RabbitMQ 配置独立持久卷
- [x] 应用和 RabbitMQ 管理页面仅绑定本机回环地址

## 验证
- [x] Docker 多阶段构建前端与 .NET 10 Web 镜像
- [x] 启动 Redis、RabbitMQ 和 Web 容器；三个容器均健康或正常运行
- [x] `/`、`/b/inbox`、`/c/chat`、`/quartz`、`/health`、`/api/auth/config` 均返回 HTTP 200
- [x] 浏览器检查前端和 Quartz 页面，无 JavaScript 页面异常
- [x] 确认 Redis 8.10.3、RabbitMQ 4.4.1、RabbitMQ 管理 API 及 Web 到 RabbitMQ 的连接
- [x] 增加只在 Development 环境显式启用的固定账号本地测试登录
- [x] 前端和 Quartz 浏览器点击登录后均获得本地测试 JWT 并进入已登录状态
- [x] 后端验证本地登录默认关闭及启用后 Quartz JWT 授权
- [x] 浏览器确认客服工作台登录后显示安全会话、Quartz 登录后管理 API 返回成功

测试 Compose 使用固定本地测试身份，没有连接组织 OIDC。客服工作台的用户中心、模型和客服组数据仍未配置，因此这些依赖相关操作会显示明确的不可用提示。
