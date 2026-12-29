import assert from "node:assert/strict";
import { createHmac, randomBytes } from "node:crypto";
import { mkdtemp, mkdir, writeFile, rm } from "node:fs/promises";
import { createServer } from "node:http";
import { createServer as createTcpServer } from "node:net";
import { tmpdir } from "node:os";
import path from "node:path";
import { spawn } from "node:child_process";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const require = createRequire(new URL("../../frontend/package.json", import.meta.url));
const { chromium } = require("@playwright/test");

// 测试专用：启动正式 Kestrel、真实签名 JWT 和隔离 SQLite，只有外部模型/目录/登录 SDK 被替代。
const root = fileURLToPath(new URL("../../", import.meta.url));
const temporary = await mkdtemp(path.join(tmpdir(), "ai-customer-browser-"));
const artifacts = path.join(root, "artifacts/browser");
await mkdir(artifacts, { recursive: true });
const key = randomBytes(48).toString("hex");
const errors = [];
const checks = [];
let log = "";
let browser;
let application;
const external = createServer(async (request, response) => {
    try {
        let text = "";
        for await (const chunk of request) text += chunk;
        const body = text ? JSON.parse(text) : {};
        response.setHeader("Content-Type", "application/json");
        let result;
        if (request.url.endsWith("/Info")) {
            result = {
                isSuccess: true,
                returnObj: { accountId: body.accountId, fullName: "浏览器客服" },
            };
        } else if (request.url.startsWith("/api/Organization/")) {
            result = { isSuccess: true, returnObj: [{ orgId: "org-a", status: 1 }] };
        } else if (request.url.endsWith("/list")) {
            result = {
                isSuccess: true,
                returnObj: [{ id: "directory-a", orgId: "org-a", name: "客服组" }],
                pager: { pageIndex: body.PageIndex, pageSize: body.PageSize, totalPage: 1, totalCount: 1 },
            };
        } else if (request.url.endsWith("/accountDetails")) {
            result = {
                isSuccess: true,
                returnObj: [{ id: "agent-a", fullName: "浏览器客服" }],
                pager: { pageIndex: body.PageIndex, pageSize: body.PageSize, totalPage: 1, totalCount: 1 },
            };
        } else if (request.url === "/v1/chat/completions" && body.stream) {
            response.setHeader("Content-Type", "text/event-stream");
            response.end(
                'data: {"id":"browser-chat","object":"chat.completion.chunk","created":1794441600,"model":"browser-test","choices":[{"index":0,"delta":{"role":"assistant","content":"请携带有效证件前往服务台办理。还有其他问题需要帮助吗？"},"finish_reason":"stop"}]}\n\ndata: [DONE]\n\n',
            );
            return;
        } else if (request.url === "/v1/chat/completions") {
            result = {
                id: "browser-classification",
                object: "chat.completion",
                created: 1794441600,
                model: "browser-test",
                choices: [
                    {
                        index: 0,
                        message: { role: "assistant", content: '{"groupId":"group_browser_support","confidence":0.9}' },
                        finish_reason: "stop",
                    },
                ],
            };
        } else if (request.url === "/notifications") {
            result = { accepted: true };
        } else {
            response.statusCode = 404;
            result = { error: "未知测试外部接口" };
        }
        response.end(JSON.stringify(result));
    } catch (error) {
        errors.push(String(error));
        response.statusCode = 500;
        response.end("{}");
    }
});

/** 为独立测试应用保留本机动态端口，不依赖用户开发服务。 */
async function freePort() {
    const socket = createTcpServer();
    await new Promise((resolve) => socket.listen(0, "127.0.0.1", resolve));
    const port = socket.address().port;
    await new Promise((resolve) => socket.close(resolve));
    return port;
}

/** 生成测试账号签名，生产应用仍执行发行者、受众、有效期和组织校验。 */
function token(account) {
    const encode = (value) => Buffer.from(JSON.stringify(value)).toString("base64url");
    const now = Math.floor(Date.now() / 1000);
    const unsigned =
        encode({ alg: "HS256", typ: "JWT" }) +
        "." +
        encode({
            iss: "browser-tests",
            aud: "browser-tests",
            exp: now + 1800,
            nbf: now - 1,
            accountId: account,
        });
    return unsigned + "." + createHmac("sha256", key).update(unsigned).digest("base64url");
}

try {
    await new Promise((resolve) => external.listen(0, "127.0.0.1", resolve));
    const dependency = `http://127.0.0.1:${external.address().port}`;
    const base = `http://127.0.0.1:${await freePort()}`;
    application = spawn(
        "dotnet",
        [path.join(root, "src/AI.Customer.Service.Web/bin/Debug/net10.0/AI.Customer.Service.dll"), "--urls", base],
        {
            cwd: path.join(root, "src/AI.Customer.Service.Web"),
            windowsHide: true,
            env: {
                ...process.env,
                ASPNETCORE_ENVIRONMENT: "Development",
                Database__Provider: "Sqlite",
                Database__ConnectionString: `Data Source=${path.join(temporary, "browser.db")}`,
                Authentication__Authority: "",
                Authentication__Issuer: "browser-tests",
                Authentication__Audience: "browser-tests",
                Authentication__ManagerAccountIds__0: "agent-a",
                Authentication__SigningKey: key,
                Realtime__VisitorTicket__SigningKey: randomBytes(48).toString("hex"),
                Assistants__Items__0__Id: "assistant-a",
                UserCenter__BaseUrl: dependency,
                Model__BaseUrl: dependency + "/v1",
                Model__Model: "browser-test",
                CustomerService__Calendar__Opens: "00:00",
                CustomerService__Calendar__Closes: "23:59:59",
                Notifications__Enabled: "false",
                Notifications__Endpoint: dependency + "/notifications",
                Quartz__Owner__Enabled: "true",
                Quartz__Owner__DatabasePath: path.join(temporary, "quartz.db"),
                Quartz__Dashboard__AllowedAccountIds__0: "agent-a",
            },
            stdio: ["ignore", "pipe", "pipe"],
        },
    );
    application.stdout.on("data", (data) => {
        log += data;
    });
    application.stderr.on("data", (data) => {
        log += data;
    });
    for (let attempt = 0; attempt < 100; attempt++) {
        if (application.exitCode !== null) throw new Error("测试宿主启动失败");
        if (
            await fetch(base + "/health")
                .then((r) => r.ok)
                .catch(() => false)
        )
            break;
        await new Promise((resolve) => setTimeout(resolve, 100));
    }
    /** 使用真实 HTTP 配置边界为页面建立接待路由，不直接写数据库。 */
    async function api(url, method = "GET", body, account = "agent-a") {
        const response = await fetch(base + url, {
            method,
            headers: { Authorization: "Bearer " + token(account), "Content-Type": "application/json" },
            body: body === undefined ? undefined : JSON.stringify(body),
        });
        const json = await response.json();
        assert.equal(response.status, 200, JSON.stringify(json));
        return json.data ?? json.returnObj;
    }
    const config = await api("/api/customer-service/configuration");
    const groups = [
        {
            id: "group_browser_support",
            name: "浏览器测试客服组",
            description: "处理浏览器测试咨询",
            enabled: true,
            matchMode: "ANY",
            matchKeywords: ["账单"],
            excludedKeywords: [],
            aiInstructions: "处理浏览器测试咨询。",
            members: [{ accountId: "agent-a", displayName: "不可信页面名称" }],
        },
    ];
    await api("/api/customer-service/configuration", "PUT", {
        version: config.version,
        groups,
        routes: [
            {
                assistantConfigId: "assistant-a",
                groupIds: groups.map((group) => group.id),
                defaultGroupId: groups[0].id,
            },
        ],
    });
    await api("/api/customer-service/configuration/chat-notifications", "PUT", {
        version: 0,
        enabled: false,
        publicBaseUrl: "https://support.example.com",
        groupHooks: {},
        clearGroupIds: [],
    });
    const today = new Intl.DateTimeFormat("en-CA", {
        timeZone: "Asia/Shanghai",
        year: "numeric",
        month: "2-digit",
        day: "2-digit",
    }).format(new Date());
    await api("/api/customer-service/configuration/calendar", "POST", {
        version: 0,
        calendarVersion: "browser-v1",
        zone: "Asia/Shanghai",
        opens: "00:00",
        closes: "23:59:59",
        overrides: { [today]: true },
    });
    browser = await chromium.launch({ headless: true, channel: process.env.PLAYWRIGHT_CHANNEL || undefined });
    /** 页面只替代外部登录 SDK，传给正式 API 的仍是可验证 JWT。 */
    async function pageFor(account) {
        const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
        page.on("pageerror", (error) => errors.push(error.message));
        page.on("response", (response) => {
            if (response.status() >= 400) {
                const url = new URL(response.url());
                errors.push(`${account} ${response.request().method()} ${response.status()} ${url.pathname}`);
            }
        });
        await page.route("**/api/auth/config", (route) =>
            route.fulfill({ json: { authority: "https://login.invalid", clientId: "test", scope: "openid" } }),
        );
        await page.route("**/auth/js/oidc-byt.min.js", (route) =>
            route.fulfill({
                contentType: "text/javascript",
                body: `window.oidcByt={OidcBytAuth:class {async getToken(){return ${JSON.stringify(token(account))}} async login(){}}};`,
            }),
        );
        return page;
    }
    const navigation = await pageFor("agent-a");
    await navigation.goto(base + "/customer-service/debug.html?assistantConfigId=assistant-a");
    for (const entry of ["visitor.html", "agent.html"]) {
        const href = await navigation.locator(`[data-entry="${entry}"]`).getAttribute("href");
        const target = new URL(href, base);
        assert.equal(target.pathname, `/customer-service/${entry}`);
        assert.equal(target.searchParams.get("assistantConfigId"), "assistant-a");
        assert.equal((await fetch(target)).status, 200);
    }
    await navigation.goto(base + "/customer-service/routing.html?assistantConfigId=assistant-a");
    await navigation.getByRole("heading", { name: "分组与营业时间", exact: true }).waitFor();
    assert.equal(new URL(navigation.url()).pathname, "/b/settings");
    assert.equal(new URL(navigation.url()).searchParams.get("assistantConfigId"), "assistant-a");
    await navigation.getByLabel("群机器人 Hook ID", { exact: true }).waitFor();
    await navigation.close();
    checks.push("调试入口正确定位静态业务页，旧设置地址实际进入 React 页面并保留助手参数");

    if (!process.argv.includes("--navigation-only")) {
        const visitor = await pageFor("visitor");
        await visitor.goto(base + "/customer-service/visitor.html?assistantConfigId=assistant-a");
        await visitor.getByText("服务已就绪", { exact: true }).waitFor();
        await visitor.locator("#user-input").fill("请问如何办理参展证？");
        await visitor.locator("#send-message").click();
        await visitor
            .locator("#chat-messages")
            .getByText("请携带有效证件前往服务台办理。还有其他问题需要帮助吗？", { exact: true })
            .waitFor();
        checks.push("访客登录、可信助手配置及真实 SSE 文本渲染");
        await visitor.locator("#followup-email").fill("visitor@example.com");
        const handoffResponse = visitor.waitForResponse(
            (response) => response.url().includes("/handoffs") && response.request().method() === "POST",
        );
        await visitor.locator("#request-handoff").click();
        const response = await handoffResponse;
        const body = await response.text();
        try {
            await visitor.getByText("正在等待客服接单", { exact: true }).waitFor({ timeout: 10_000 });
        } catch (error) {
            console.error("Handoff response", response.status(), body);
            console.error(
                "Handoff page state",
                await visitor.locator("#handoff-result").textContent(),
                await visitor.locator("#waiting-status").textContent(),
            );
            throw error;
        }
        const id = await visitor.locator("#conversation-id").textContent();
        const agent = await pageFor("agent-a");
        await agent.goto(base + "/customer-service/agent.html?assistantConfigId=assistant-a");
        await agent.locator("#agent-queue-list button").first().click();
        await agent.locator("#agent-claim").click();
        await agent.locator("#agent-input").fill("您好，人工客服为您服务。");
        await agent.locator("#agent-send").click();
        await visitor.reload();
        await visitor.getByText("您好，人工客服为您服务。", { exact: true }).waitFor();
        await visitor.locator("#user-input").fill("请帮我核实办证时间。");
        await visitor.locator("#send-message").click();
        await agent.locator("#agent-queue").click();
        await agent.locator("#agent-queue-list button").first().click();
        await agent.getByText("请帮我核实办证时间。", { exact: true }).waitFor();
        await agent.locator("#agent-queue").click();
        await agent.locator("#agent-queue-list button").first().click();
        await Promise.all([
            agent.waitForResponse(
                (response) => response.url().includes("/resolve") && response.request().method() === "POST",
            ),
            agent.locator("#agent-resolve").click(),
        ]);
        await visitor.reload();
        await visitor.getByText("接待已结束，可继续向 AI 咨询", { exact: true }).waitFor();
        checks.push("离线默认客服直接认领、SignalR 连接、序号补读及结束后的持久状态恢复");
        const reactVisitor = await pageFor("visitor");
        const connected = reactVisitor
            .waitForEvent("websocket", (socket) => socket.url().includes("/hubs/visitor"))
            .then((socket) =>
                socket.waitForEvent("framereceived", {
                    predicate: (frame) => String(frame.payload).includes("{}"),
                    timeout: 10000,
                }),
            );
        await reactVisitor.goto(
            base + "/c/chat?assistantConfigId=assistant-a&conversationId=" + encodeURIComponent(id),
        );
        await reactVisitor.getByText("您好，人工客服为您服务。", { exact: true }).waitFor();
        await connected;
        await reactVisitor.close();
        checks.push("React 访客恢复已结束接待的人工历史，并完成真实 SignalR 握手");
        const emailVisitor = await pageFor("email-visitor");
        await emailVisitor.goto(base + "/customer-service/visitor.html?assistantConfigId=assistant-a");
        await emailVisitor.getByText("服务已就绪", { exact: true }).waitFor();
        await emailVisitor.locator("#followup-email").fill("visitor@example.com");
        await emailVisitor.locator("#request-handoff").click();
        await emailVisitor.locator("#followup-email").fill("visitor@example.com");
        await emailVisitor.locator("#email-followup").click();
        await emailVisitor.getByText(/已创建跟进工单。/).waitFor();
        await agent.locator("#agent-followups").click();
        await agent.locator("#agent-followup-list button").first().waitFor();
        checks.push("首条咨询前直接申请、邮件跟进工单创建并显示在客服队列");
        await visitor.screenshot({ path: path.join(artifacts, "visitor.png"), fullPage: true });
        await agent.screenshot({ path: path.join(artifacts, "agent.png"), fullPage: true });
        const dashboard = await pageFor("agent-a");
        await dashboard.goto(base + "/quartz");
        await dashboard.locator('#tabs [data-panel="jobs"]').click();
        await dashboard.locator("#jobs-table tr").first().waitFor();
        assert.equal(await dashboard.locator("html").getAttribute("lang"), "zh-CN");
        assert.equal(await dashboard.locator("h1").textContent(), "调度任务管理");
        await dashboard.locator("#job-state-filter").selectOption("UNSCHEDULED");
        await dashboard.waitForFunction(
            () =>
                document.querySelectorAll("#jobs-table tr").length === 0 &&
                document.querySelector("#jobs-empty").classList.contains("visible"),
        );
        await dashboard.locator("#job-state-filter").selectOption("ACTIVE");
        await dashboard.locator("#jobs-table tr").first().waitFor();
        await dashboard.locator("#language-select").selectOption("en");
        assert.equal(await dashboard.locator("h1").textContent(), "Scheduled jobs");
        assert.equal(await dashboard.evaluate(() => localStorage.getItem("quartz-dashboard-language")), "en");
        await dashboard.locator("#language-select").selectOption("zh-CN");
        await dashboard.locator("#job-state-filter").selectOption("");
        const dashboardScript = await dashboard.evaluate(() =>
            fetch("/quartz/dashboard.js").then((response) => response.text()),
        );
        assert.ok(dashboardScript.includes('dialog.close("cancel")'));
        await dashboard.locator("#create-job-button").click();
        await dashboard.locator("#editor-dialog").locator(".dialog-actions button[value=cancel]").click();
        await dashboard.waitForFunction(() => !document.querySelector("#editor-dialog").open);
        await dashboard.locator("#create-job-button").click();
        await dashboard.locator("#typeId").selectOption("reliable-task-dispatch");
        await dashboard.locator("#name").fill("browser-scan");
        await dashboard.locator("#group").fill("manual");
        await dashboard.locator("#dialog-save").click();
        await dashboard.getByText("browser-scan", { exact: true }).waitFor();
        await dashboard.locator('#tabs [data-panel="triggers"]').click();
        await dashboard.locator("#create-trigger-button").click();
        await dashboard.locator("#jobKey").selectOption("manual/browser-scan");
        await dashboard.locator("#name").fill("browser-interval");
        await dashboard.locator("#group").fill("manual");
        await dashboard.locator("#repeatIntervalSeconds").fill("60");
        await dashboard.locator("#repeatCount").fill("3");
        await dashboard.locator("#dialog-save").click();
        await dashboard.getByText("browser-interval", { exact: true }).waitFor();
        await dashboard.locator("#trigger-state-filter").selectOption("Paused");
        await dashboard.waitForFunction(
            () =>
                document.querySelectorAll("#triggers-table tr").length === 0 &&
                document.querySelector("#triggers-empty").classList.contains("visible"),
        );
        await dashboard.locator("#trigger-state-filter").selectOption("Normal");
        await dashboard.locator("#triggers-table tr").filter({ hasText: "browser-interval" }).waitFor();
        await dashboard
            .locator("#triggers-table tr")
            .filter({ hasText: "browser-interval" })
            .getByRole("button", { name: "编辑" })
            .click();
        assert.equal(await dashboard.locator("#repeatIntervalSeconds").inputValue(), "60");
        assert.equal(await dashboard.locator("#repeatCount").inputValue(), "3");
        await dashboard.locator("#dialog-save").click();
        await dashboard.locator('#tabs [data-panel="calendars"]').click();
        await dashboard.locator("#create-calendar-button").click();
        await dashboard.locator("#name").fill("browser-holidays");
        await dashboard.locator("#timeZoneId").fill("Asia/Shanghai");
        await dashboard.locator("#excludedDates").fill("2027-01-01");
        await dashboard.locator("#dialog-save").click();
        await dashboard.getByText("browser-holidays", { exact: true }).waitFor();
        await dashboard.setViewportSize({ width: 390, height: 844 });
        await dashboard.locator('#tabs [data-panel="calendars"]').waitFor();
        assert.ok(await dashboard.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
        await dashboard.close();
        checks.push("内嵌 Quartz Dashboard 中英文切换、取消后重复编辑、Job/Trigger/Calendar 管理与计划回填");

        assert.ok(id.startsWith("session_"));
    }
    assert.deepEqual(errors, []);
    console.log(JSON.stringify({ passed: checks.length, checks, browserErrors: errors }, null, 2));
} finally {
    await browser?.close();
    if (application && application.exitCode === null) {
        application.kill();
        await new Promise((resolve) => application.once("exit", resolve));
    }
    await new Promise((resolve) => external.close(resolve));
    await writeFile(path.join(artifacts, "server.log"), log);
    await writeFile(path.join(artifacts, "result.json"), JSON.stringify({ checks, errors }, null, 2));
    // 只移除本测试刚创建并保存的临时目录，保留项目数据。
    assert.ok(path.resolve(temporary).startsWith(path.resolve(tmpdir()) + path.sep));
    await rm(temporary, { recursive: true, force: true });
}
