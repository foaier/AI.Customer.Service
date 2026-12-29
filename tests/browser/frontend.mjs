import assert from "node:assert/strict";
import { fileURLToPath } from "node:url";
import { createRequire } from "node:module";
import { createServer } from "../../frontend/node_modules/vite/dist/node/index.js";

const require = createRequire(new URL("../../frontend/package.json", import.meta.url));
const { chromium, expect } = require("@playwright/test");

// 运行真实 React 页面；仅替代外部登录、API 和 SignalR 传输。API 的持久化与权限另由 .NET 集成测试覆盖。
const root = fileURLToPath(new URL("../../frontend", import.meta.url));
const server = await createServer({
    root,
    server: { host: "127.0.0.1", port: 0, strictPort: false },
    logLevel: "error",
});
let browser;
try {
    await server.listen();
    const base = `http://127.0.0.1:${server.httpServer.address().port}`;
    browser = await chromium.launch({ headless: true, channel: process.env.PLAYWRIGHT_CHANNEL || undefined });
    const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
    const errors = [];
    page.on("pageerror", (error) => errors.push(error.message));
    await page.addInitScript(() => {
        window.AUTH_SCRIPTS_READY = Promise.resolve();
        window.OIDC_CONFIG = { getConfig: () => ({}) };
        window.oidcByt = {
            OidcBytAuth: class {
                async getToken() {
                    return "frontend-test-only";
                }
            },
        };
    });
    const episodes = ["read", "unread"].map((id, index) => ({
        episodeId: id,
        scope: { conversationId: id, assistantConfigId: "assistant-a" },
        status: "ACTIVE",
        version: 1,
        principalId: `访客-${id}`,
        requestedAt: new Date().toISOString(),
        unreadCount: index,
        lastVisitorSeq: 1,
        readSeq: 1 - index,
    }));
    const groups = [
        {
            id: "group_support",
            name: "综合客服组",
            description: "处理综合咨询",
            enabled: true,
            matchMode: "ANY",
            matchKeywords: ["咨询"],
            excludedKeywords: [],
            aiInstructions: "处理综合咨询。",
            members: [{ accountId: "agent-a", displayName: "浏览器客服" }],
        },
    ];
    let chat = {
        version: 0,
        enabled: false,
        deploymentEnabled: true,
        publicBaseUrl: "",
        groups: groups.map((group) => ({
            id: group.id,
            name: group.name,
            enabled: group.enabled,
            hookConfigured: false,
            maskedHook: null,
            hookVersion: 0,
        })),
    };
    let configMissing = false;
    let conflict = false;
    let puts = 0;
    let queueReads = 0;
    let freshFollowupClaimed = false;
    let freshFollowupReplied = false;
    const receipts = [];
    const messageReads = [];
    let inboxSocket;
    let negotiationNumber = 0;
    const notificationToken = "test-snapshot";
    const summary = () => ({
        unreadMessageCount: 1,
        unreadConversationCount: 1,
        newFollowupCount: 0,
        pendingReceptionCount: 0,
        changeToken: notificationToken,
    });
    await page.route("**/hubs/agent/negotiate*", (route) => {
        const id = `test-connection-${++negotiationNumber}`;
        return route.fulfill({
            json: {
                negotiateVersion: 1,
                connectionId: id,
                connectionToken: id,
                availableTransports: [{ transport: "WebSockets", transferFormats: ["Text", "Binary"] }],
            },
        });
    });
    await page.routeWebSocket(/\/hubs\/agent/, (socket) => {
        const url = new URL(socket.url());
        assert.equal(url.pathname, "/hubs/agent", "React 页面应使用客服 SignalR Hub");
        assert.ok(url.searchParams.has("access_token"), "SignalR WebSocket 使用短时 HTTP JWT 查询参数");
        if (url.searchParams.get("assistantConfigId") === "assistant-a") inboxSocket = socket;
        let handshaken = false;
        socket.onMessage((message) => {
            if (handshaken) return;
            assert.match(String(message), /"protocol":"json"/);
            handshaken = true;
            socket.send("{}\u001e");
        });
    });
    let heldHistory;
    let holdHistory = false;
    await page.route(
        (url) => url.pathname.startsWith("/api/"),
        async (route) => {
            const url = new URL(route.request().url());
            const path = url.pathname;
            let data;
            let status = 200;
            if (path === "/api/assistant/config/list")
                data = ["a", "b"].map((id) => ({
                    id: `assistant-${id}`,
                    name: `助手${id}`,
                }));
            else if (path.endsWith("/agents/queue")) {
                queueReads++;
                data = { episodes: url.searchParams.get("assistantConfigId") === "assistant-b" ? [] : episodes };
            } else if (path.endsWith("/availability")) data = { status: "AWAY", version: 0 };
            else if (path.endsWith("/inbox/summary")) data = summary();
            else if (path.endsWith("/messages")) {
                const id = path.split("/").at(-2);
                messageReads.push(id);
                data = {
                    messages: [
                        {
                            messageId: `message-${id}`,
                            seq: 1,
                            senderRole: "VISITOR",
                            content: `${id} 最新留言`,
                            createdAt: new Date().toISOString(),
                        },
                    ],
                };
            } else if (path.endsWith("/history")) {
                if (holdHistory && path.includes("/read/")) {
                    heldHistory = route;
                    return;
                }
                data = [];
            } else if (path.endsWith("/receipts")) {
                receipts.push(route.request().postDataJSON());
                data = {};
            } else if (path.endsWith("/configuration/chat-notifications")) {
                if (configMissing) {
                    status = 404;
                    data = { message: "未初始化" };
                } else if (route.request().method() === "PUT") {
                    puts++;
                    const body = route.request().postDataJSON();
                    assert.deepEqual(Object.keys(body).sort(), [
                        "clearGroupIds",
                        "enabled",
                        "groupHooks",
                        "publicBaseUrl",
                        "version",
                    ]);
                    if (conflict) {
                        status = 409;
                        data = { message: "群通知配置版本已变化，请重新加载" };
                    } else {
                        chat = {
                            ...chat,
                            ...body,
                            groups: chat.groups.map((group) => {
                                if (body.clearGroupIds.includes(group.id))
                                    return {
                                        ...group,
                                        hookConfigured: false,
                                        maskedHook: null,
                                        hookVersion: group.hookVersion + 1,
                                    };
                                const hook = body.groupHooks[group.id];
                                return hook
                                    ? {
                                          ...group,
                                          hookConfigured: true,
                                          maskedHook: "••••-123",
                                          hookVersion: group.hookVersion + 1,
                                      }
                                    : group;
                            }),
                            version: chat.version + 1,
                        };
                        data = chat;
                    }
                } else data = chat;
            } else if (path.endsWith("/configuration/calendar"))
                data = {
                    version: 0,
                    calendarVersion: "v1",
                    zone: "Asia/Shanghai",
                    opens: "09:00",
                    closes: "18:00",
                    overrides: {},
                };
            else if (path.endsWith("/configuration")) data = { version: 1, groups, routes: [] };
            else if (path.includes("/agents/conversations/") && path.includes("/followups/") && path.endsWith("/form"))
                data = {
                    version: freshFollowupClaimed ? 2 : 1,
                    contactName: "访客甲",
                    content: "请协助查询订单进度",
                };
            else if (
                path.includes("/agents/conversations/") &&
                path.includes("/followups/") &&
                path.endsWith("/claim")
            ) {
                freshFollowupClaimed = true;
                data = { state: "CLAIMED", version: 2, assignedTo: "浏览器客服" };
            } else if (
                path.includes("/agents/conversations/") &&
                path.includes("/followups/") &&
                path.endsWith("/reply")
            ) {
                freshFollowupReplied = true;
                data = { state: "PENDING", version: 2, subject: "回复主题", content: "回复正文" };
            } else if (path.includes("/agents/conversations/") && path.includes("/followups/"))
                data = freshFollowupReplied ? { state: "PENDING", version: 2 } : { state: "OPEN", version: 1 };
            else if (path.endsWith("/agents/followups"))
                data = {
                    followups: [
                        {
                            scope: { conversationId: "seen" },
                            episodeId: "seen",
                            ticketId: "已查看工单",
                            submittedAt: new Date().toISOString(),
                            state: "OPEN",
                            hasUnseen: false,
                        },
                        {
                            scope: { conversationId: "fresh" },
                            episodeId: "fresh",
                            ticketId: "新留言工单",
                            submittedAt: new Date().toISOString(),
                            state: freshFollowupReplied ? "REPLIED" : freshFollowupClaimed ? "CLAIMED" : "OPEN",
                            assignedTo: freshFollowupClaimed ? "浏览器客服" : undefined,
                            hasUnseen: !freshFollowupClaimed,
                        },
                    ],
                    page: 1,
                    size: 50,
                    hasMore: false,
                };
            else throw new Error(`未预期接口 ${path}`);
            await route.fulfill({ status, json: status === 200 ? { code: "OK", data } : data });
        },
    );

    await page.goto(base + "/b/inbox?assistantConfigId=assistant-a");
    await expect(page.locator(".realtime-indicator")).toContainText("实时已连接");
    await expect(page.locator(".queue-item").first()).toContainText("访客-unread");
    await expect(page.locator(".queue-preview").first()).toHaveText("unread 最新留言");
    await expect(page.locator(".queue-preview").last()).toHaveText("read 最新留言");
    await page.screenshot({ path: "C:/Users/Admin/AppData/Local/Temp/customer-service-desktop.png", fullPage: true });
    await expect(page.locator(".availability-switch button.selected")).toContainText("暂离");
    const statusFilters = page.getByRole("group", { name: "筛选接待状态" });
    await statusFilters.getByRole("button", { name: /待接单/ }).click();
    await expect(page.locator(".queue-item")).toHaveCount(0);
    await expect(page.locator(".queue-empty")).toContainText("没有匹配的会话");
    await statusFilters.getByRole("button", { name: /接待中/ }).click();
    await expect(page.locator(".queue-item")).toHaveCount(2);
    await page.getByLabel("搜索接待会话").fill("unread");
    await expect(page.locator(".queue-item")).toHaveCount(1);
    await expect(page.locator(".queue-item")).toContainText("访客-unread");
    await page.getByLabel("清除会话搜索").click();
    await statusFilters.getByRole("button", { name: /全部/ }).click();
    assert.equal(receipts.length, 0, "后台预览不能标记已读");
    const previewsLoaded = messageReads.length;
    const originalReads = queueReads;
    for (let i = 0; i < 5; i++)
        inboxSocket.send(JSON.stringify({ type: 1, target: "InboxChanged", arguments: [] }) + "\u001e");
    await expect.poll(() => queueReads).toBe(originalReads + 1);
    assert.equal(messageReads.length, previewsLoaded, "相同水位的预览应复用");
    holdHistory = true;
    await page.locator(".queue-item").filter({ hasText: "访客-read" }).click();
    await expect.poll(() => Boolean(heldHistory)).toBe(true);
    await page.locator(".queue-item").filter({ hasText: "访客-unread" }).click();
    await expect.poll(() => receipts.length).toBe(1);
    await heldHistory.fulfill({
        json: { code: "OK", data: [{ id: "late", role: "assistant", content: "迟到的旧会话" }] },
    });
    await expect(page.locator(".conversation-panel")).not.toContainText("迟到的旧会话");
    await page.getByLabel("切换助手").selectOption("assistant-b");
    await expect(page.locator(".queue-item")).toHaveCount(0);
    await expect(page.getByText("选择一条接待记录", { exact: true })).toBeVisible();
    console.log("PASS 会话预览、未读排序、预览无 READ、实时去重、旧响应隔离、助手切换");

    await page.getByRole("link", { name: "分组与营业时间" }).click();
    const form = page.locator(".chat-notification-section");
    await expect(form.getByRole("button", { name: "保存通知配置" })).toBeDisabled();
    await form.getByLabel("群机器人 Hook ID", { exact: true }).fill("support-hook-123");
    await form.getByRole("button", { name: "保存通知配置" }).click();
    await expect(form.getByRole("status")).toHaveText("客服组通知配置已保存。");
    assert.equal(puts, 1);
    await expect(form.getByRole("button", { name: "保存通知配置" })).toBeDisabled();
    const reloadResponse = page.waitForResponse(
        (response) => response.url().includes("chat-notifications") && response.request().method() === "GET",
    );
    await form.getByRole("button", { name: "重新读取" }).click();
    await reloadResponse;
    await expect(form.getByRole("button", { name: "重新读取" })).toBeEnabled();
    await expect(form.getByLabel("群机器人 Hook ID", { exact: true })).toHaveValue("");
    await expect(form.locator(".chat-group-notification__heading")).toContainText("综合客服组");
    await expect(form.getByLabel("群机器人 Hook ID", { exact: true })).toHaveAttribute(
        "placeholder",
        /已配置 ••••-123/,
    );
    await expect(form.getByLabel("启用消息推送", { exact: true })).not.toBeChecked();
    assert.ok(
        (await page
            .locator(".assistant-group-routing select")
            .first()
            .evaluate((element) => element.getBoundingClientRect().width)) > 180,
        "接待组选择框应有充足的点击宽度",
    );
    await page.screenshot({
        path: "C:/Users/Admin/AppData/Local/Temp/customer-service-desktop-settings.png",
        fullPage: true,
    });
    await expect(form.getByRole("combobox", { name: "通知通道" })).toHaveCount(0);
    await expect(form.getByLabel(/API Token/)).toHaveCount(0);
    await form.getByLabel("启用消息推送", { exact: true }).check();
    await form.getByLabel("客服站点地址", { exact: true }).fill("https://support.example.com");
    await form.getByRole("button", { name: "保存通知配置" }).click();
    await expect(form.getByRole("button", { name: "保存通知配置" })).toBeDisabled();
    assert.equal(chat.enabled, true);
    await form.getByLabel("启用消息推送", { exact: true }).uncheck();
    await form.getByRole("button", { name: "保存通知配置" }).click();
    await expect(form.getByRole("button", { name: "保存通知配置" })).toBeDisabled();
    assert.equal(chat.enabled, false);
    chat.deploymentEnabled = false;
    await form.getByRole("button", { name: "重新读取" }).click();
    await expect(form.getByText("服务器尚未启用外发推送，当前只能保存配置。")).toBeVisible();
    conflict = true;
    await form.getByLabel("群机器人 Hook ID", { exact: true }).fill("support-hook-new");
    await form.getByRole("button", { name: "保存通知配置" }).click();
    await expect(form.getByRole("alert")).toContainText("版本已变化");
    await expect(form.getByLabel("群机器人 Hook ID", { exact: true })).toHaveValue("support-hook-new");
    await page.setViewportSize({ width: 390, height: 844 });
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
    configMissing = true;
    await form.getByRole("button", { name: "重新读取" }).click();
    await expect(form.getByRole("alert")).toContainText("暂时不能保存");
    await expect(form.getByLabel("群机器人 Hook ID", { exact: true })).toHaveCount(0);
    console.log("PASS 群配置保存/重读、无变化禁用、冲突保留草稿、404 禁用、移动端布局");
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.getByRole("link", { name: "邮件跟进" }).click();
    await expect(page.locator(".followup-row").first()).toContainText("新留言工单");
    episodes[0].status = "REQUESTED";
    await page.goto(base + "/b/inbox?assistantConfigId=assistant-a&conversationId=read");
    await expect(page.locator(".conversation-panel").getByRole("button", { name: "认领并查看" })).toBeVisible();
    episodes[0].status = "ACTIVE";
    await page.goto(base + "/b/inbox");
    await page.setViewportSize({ width: 390, height: 844 });
    const menuButton = page.getByRole("button", { name: "打开导航" });
    await menuButton.click();
    const navigation = page.getByRole("dialog", { name: "工作台导航" });
    await expect(navigation).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(page.getByRole("dialog")).toHaveCount(0);
    await expect(menuButton).toBeFocused();
    await menuButton.click();
    await expect(navigation.getByRole("link", { name: "邮件跟进" })).toBeVisible();
    await navigation.getByRole("link", { name: "邮件跟进" }).click();
    await expect(page.locator(".navigation-container")).toBeHidden();
    await expect(page.locator(".followup-row").first()).toContainText("新留言工单");
    const freshTicket = page.locator(".followup-row").filter({ hasText: "新留言工单" });
    await freshTicket.click();
    await expect(page.getByRole("button", { name: "认领留言" })).toBeEnabled();
    await page.getByRole("button", { name: "认领留言" }).click();
    await expect(page.getByLabel("邮件主题")).toBeVisible();
    await page.getByLabel("邮件主题").fill("订单进度说明");
    await page.getByLabel("回复内容").fill("已收到你的咨询，我们正在核实。");
    await page.getByRole("button", { name: "返回工单列表" }).click();
    await expect(page.locator(".followup-list-panel")).toBeVisible();
    await freshTicket.click();
    await expect(page.getByLabel("邮件主题")).toHaveValue("订单进度说明");
    await expect(page.getByLabel("回复内容")).toHaveValue("已收到你的咨询，我们正在核实。");
    await page.screenshot({ path: "C:/Users/Admin/AppData/Local/Temp/customer-service-mobile.png", fullPage: true });
    await page.getByRole("button", { name: "提交最终回复" }).click();
    await expect(page.getByRole("status")).toContainText("邮件回复已登记");
    await expect(page.getByLabel("回复内容")).toBeDisabled();
    await page.getByRole("button", { name: "返回工单列表" }).click();
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.goto(base + "/b/inbox?assistantConfigId=assistant-a");
    await expect(page.locator(".queue-item")).toHaveCount(2);
    await page.locator(".queue-item").filter({ hasText: "访客-unread" }).click();
    const customerDetails = page.getByRole("complementary", { name: "访客资料" });
    await expect(customerDetails).toBeVisible();
    await expect(customerDetails).toContainText("访客-unread");
    await page.screenshot({
        path: "C:/Users/Admin/AppData/Local/Temp/customer-service-desktop-inbox.png",
        fullPage: true,
    });
    await page.goto(base + "/b/inbox?assistantConfigId=assistant-a");
    await page.setViewportSize({ width: 390, height: 844 });
    await page.locator(".queue-item").filter({ hasText: "访客-unread" }).click();
    await expect(page.locator(".conversation-panel")).toBeVisible();
    await expect(page.locator(".queue-panel")).toBeHidden();
    const detailsToggle = page.getByRole("button", { name: "查看访客资料" });
    await detailsToggle.click();
    await expect(page.getByRole("dialog", { name: "访客资料" })).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(page.getByRole("dialog", { name: "访客资料" })).toHaveCount(0);
    await expect(detailsToggle).toBeFocused();
    await page.getByLabel("回复访客").fill("手机端待发送回复");
    await page.getByRole("button", { name: "返回接待队列" }).click();
    await page.locator(".queue-item").filter({ hasText: "访客-read" }).click();
    await page.getByRole("button", { name: "返回接待队列" }).click();
    await page.locator(".queue-item").filter({ hasText: "访客-unread" }).click();
    await expect(page.getByLabel("回复访客")).toHaveValue("手机端待发送回复");
    await page.evaluate(() => {
        window.scrollTo(0, 0);
        (document.activeElement instanceof HTMLElement ? document.activeElement : null)?.blur();
    });
    await page.screenshot({
        path: "C:/Users/Admin/AppData/Local/Temp/customer-service-mobile-inbox.png",
        fullPage: true,
    });
    await page.getByRole("button", { name: "返回接待队列" }).click();
    await expect(page.locator(".queue-panel")).toBeVisible();
    for (const width of [320, 375, 390, 768, 1024, 1440]) {
        await page.setViewportSize({ width, height: 844 });
        assert.equal(
            await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth),
            true,
            `客服接待页在 ${width}px 下不应出现横向滚动`,
        );
    }
    assert.deepEqual(errors, []);
    console.log("PASS 搜索和状态筛选、移动端导航对话框键盘关闭与无横向滚动");
    console.log("PASS 企微推送开关、部署关闭提示、深链接定位且不自动认领");
    assert.deepEqual(errors, []);
    console.log("PASS 留言未查看优先；无浏览器运行错误");
    console.log("PASS 手机工单列表/详情切换、回复草稿保留和发送状态、接待回复草稿保留");
} finally {
    await browser?.close();
    await server.close();
}
