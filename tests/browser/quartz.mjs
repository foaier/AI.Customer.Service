import assert from "node:assert/strict";
import { createHmac, randomBytes } from "node:crypto";
import { mkdtemp, rm } from "node:fs/promises";
import { createServer as createTcpServer } from "node:net";
import { tmpdir } from "node:os";
import path from "node:path";
import { spawn } from "node:child_process";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const require = createRequire(new URL("../../frontend/package.json", import.meta.url));
const { chromium } = require("@playwright/test");
const root = fileURLToPath(new URL("../../", import.meta.url));
const temporary = await mkdtemp(path.join(tmpdir(), "ai-customer-quartz-browser-"));
const key = randomBytes(48).toString("hex");
const errors = [];
let application;
let browser;

function token(account) {
    const encode = (value) => Buffer.from(JSON.stringify(value)).toString("base64url");
    const now = Math.floor(Date.now() / 1000);
    const unsigned =
        encode({ alg: "HS256", typ: "JWT" }) +
        "." +
        encode({ iss: "quartz-browser-tests", aud: "quartz-browser-tests", exp: now + 1800, nbf: now - 1, accountId: account });
    return unsigned + "." + createHmac("sha256", key).update(unsigned).digest("base64url");
}

async function freePort() {
    const socket = createTcpServer();
    await new Promise((resolve) => socket.listen(0, "127.0.0.1", resolve));
    const port = socket.address().port;
    await new Promise((resolve) => socket.close(resolve));
    return port;
}

try {
    const base = `http://127.0.0.1:${await freePort()}`;
    application = spawn("dotnet", [path.join(root, "src/AI.Customer.Service.Web/bin/Debug/net10.0/AI.Customer.Service.dll"), "--urls", base], {
        cwd: path.join(root, "src/AI.Customer.Service.Web"),
        windowsHide: true,
        env: {
            ...process.env,
            ASPNETCORE_ENVIRONMENT: "Development",
            Database__Provider: "Sqlite",
            Database__ConnectionString: `Data Source=${path.join(temporary, "customer.db")}`,
            Authentication__Authority: "",
            Authentication__Issuer: "quartz-browser-tests",
            Authentication__Audience: "quartz-browser-tests",
            Authentication__SigningKey: key,
            Realtime__VisitorTicket__SigningKey: randomBytes(48).toString("hex"),
            Quartz__Owner__Enabled: "true",
            Quartz__Owner__DatabasePath: path.join(temporary, "quartz.db"),
            Quartz__Dashboard__AllowedAccountIds__0: "agent-a",
        },
        stdio: ["ignore", "pipe", "pipe"],
    });
    let log = "";
    application.stdout.on("data", (data) => (log += data));
    application.stderr.on("data", (data) => (log += data));

    let ready = false;
    for (let attempt = 0; attempt < 100; attempt++) {
        if (application.exitCode !== null) throw new Error(`Quartz 浏览器测试宿主启动失败：${log}`);
        ready = await fetch(base + "/health")
            .then((response) => response.ok)
            .catch(() => false);
        if (ready) break;
        await new Promise((resolve) => setTimeout(resolve, 100));
    }
    assert.ok(ready, `Quartz 浏览器测试宿主未就绪：${log}`);

    browser = await chromium.launch({ headless: true, channel: process.env.PLAYWRIGHT_CHANNEL || undefined });
    const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
    page.on("pageerror", (error) => errors.push(error.message));
    page.on("response", (response) => {
        if (response.status() >= 400) errors.push(`${response.status()} ${new URL(response.url()).pathname}`);
    });
    await page.route("**/api/auth/config", (route) => route.fulfill({ json: { authority: "https://login.invalid", clientId: "test", scope: "openid" } }));
    await page.route("**/auth/js/oidc-byt.min.js", (route) =>
        route.fulfill({
            contentType: "text/javascript",
            body: `window.oidcByt={OidcBytAuth:class {async getToken(){return ${JSON.stringify(token("agent-a"))}} async login(){}}};`,
        }),
    );

    await page.goto(base + "/quartz");
    await page.locator("#scheduler-status").waitFor();
    await page.locator('#tabs [data-panel="jobs"]').click();
    await page.locator("#jobs-table tr").first().waitFor();
    assert.equal(await page.locator("html").getAttribute("lang"), "zh-CN");
    assert.equal(await page.locator("h1").textContent(), "调度任务管理");

    await page.locator("#job-state-filter").selectOption("UNSCHEDULED");
    await page.waitForFunction(() => document.querySelectorAll("#jobs-table tr").length === 0 && document.querySelector("#jobs-empty").classList.contains("visible"));
    await page.locator("#job-state-filter").selectOption("ACTIVE");
    await page.locator("#jobs-table tr").first().waitFor();

    await page.locator("#language-select").selectOption("en");
    assert.equal(await page.locator("h1").textContent(), "Scheduled jobs");
    assert.equal(await page.evaluate(() => localStorage.getItem("quartz-dashboard-language")), "en");
    await page.locator("#language-select").selectOption("zh-CN");
    await page.locator("#job-state-filter").selectOption("");

    await page.locator("#create-job-button").click();
    await page.locator("#typeId").selectOption("reliable-task-dispatch");
    await page.locator("#name").fill("quartz-browser-scan");
    await page.locator("#group").fill("manual");
    await page.locator("#dialog-save").click();
    await page.locator("#jobs-table tr").filter({ hasText: "quartz-browser-scan" }).waitFor();

    await page.locator('#tabs [data-panel="triggers"]').click();
    await page.locator("#create-trigger-button").click();
    await page.locator("#jobKey").selectOption("manual/quartz-browser-scan");
    await page.locator("#name").fill("quartz-browser-interval");
    await page.locator("#group").fill("manual");
    await page.locator("#repeatIntervalSeconds").fill("60");
    await page.locator("#repeatCount").fill("3");
    await page.locator("#dialog-save").click();
    await page.locator("#triggers-table tr").filter({ hasText: "quartz-browser-interval" }).waitFor();

    await page.locator("#trigger-state-filter").selectOption("Paused");
    await page.waitForFunction(() => document.querySelectorAll("#triggers-table tr").length === 0 && document.querySelector("#triggers-empty").classList.contains("visible"));
    await page.locator("#trigger-state-filter").selectOption("Normal");
    const triggerRow = page.locator("#triggers-table tr").filter({ hasText: "quartz-browser-interval" });
    await triggerRow.waitFor();
    await triggerRow.getByRole("button", { name: "暂停" }).click();
    await page.locator("#trigger-state-filter").selectOption("Paused");
    await page.locator("#triggers-table tr").filter({ hasText: "quartz-browser-interval" }).waitFor();
    await page.locator("#triggers-table tr").filter({ hasText: "quartz-browser-interval" }).getByRole("button", { name: "恢复" }).click();

    await page.setViewportSize({ width: 390, height: 844 });
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
    assert.deepEqual(errors, []);
    console.log("PASS Quartz Dashboard 中文默认、英文切换、Job/Trigger 状态筛选及窄屏操作");
} finally {
    await browser?.close();
    if (application && application.exitCode === null) {
        application.kill();
        await new Promise((resolve) => application.once("exit", resolve));
    }
    assert.ok(path.resolve(temporary).startsWith(path.resolve(tmpdir()) + path.sep));
    await rm(temporary, { recursive: true, force: true });
}
