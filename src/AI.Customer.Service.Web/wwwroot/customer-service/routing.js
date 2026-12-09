(function () {
    "use strict";
    const element = (id) => document.getElementById(id);
    const base = (location.pathname.includes("/ai_chat/") ? "/ai_chat" : "") + "/api";
    let authReady;
    let busy = false;
    element("assistant").value = new URL(location.href).searchParams.get("assistantConfigId") || "";

    async function authenticate() {
        if (!authReady) {
            authReady = (async () => {
                if (typeof OIDC_CONFIG === "undefined") {
                    await new Promise((resolve, reject) => {
                        const timer = setTimeout(() => reject(new Error("登录组件加载超时，请刷新重试")), 15000);
                        document.addEventListener("auth-scripts-loaded", (event) => {
                            clearTimeout(timer);
                            event.detail?.error ? reject(new Error("登录组件加载失败")) : resolve();
                        }, { once: true });
                    });
                }
                await authManager.init();
            })().catch((error) => {
                authReady = null;
                throw error;
            });
        }
        await authReady;
    }

    async function request(path) {
        await authenticate();
        const token = await authManager.getToken();
        const authorization = authManager.getAuthorizationHeader(token);
        if (!authorization) throw new Error("请先登录");
        const response = await fetch(base + path, {
            credentials: "same-origin",
            cache: "no-store",
            headers: { Authorization: authorization, "Content-Type": "application/json" },
        });
        const body = await response.json();
        if (!response.ok || body.isSuccess === false) throw new Error(body.message || body.businessMessage || "HTTP " + response.status);
        return body.data !== undefined ? body.data : body.returnObj !== undefined ? body.returnObj : body;
    }

    async function run(action) {
        if (busy) return;
        busy = true;
        const status = element("status");
        status.dataset.error = "false";
        document.querySelectorAll("button").forEach((button) => { button.disabled = true; });
        try {
            await action();
        } catch (error) {
            status.textContent = error.message;
            status.dataset.error = "true";
        } finally {
            busy = false;
            document.querySelectorAll("button").forEach((button) => { button.disabled = false; });
        }
    }

    function updateLinks() {
        const query = new URLSearchParams();
        const assistantId = element("assistant").value.trim();
        if (assistantId) query.set("assistantConfigId", assistantId);
        document.querySelectorAll("[data-entry]").forEach((link) => {
            const target = new URL(link.dataset.entry, location.origin);
            target.search = query.toString();
            link.href = target.href;
        });
    }

    element("load-assistants").addEventListener("click", () => run(async () => {
        const assistants = await request("/assistant/config/listAssistants");
        const select = element("assistant-list");
        select.replaceChildren();
        for (const assistant of assistants) {
            const option = document.createElement("option");
            option.value = assistant.assistantConfigId;
            option.textContent = assistant.buttonName || assistant.assistantConfigId;
            select.append(option);
        }
        if (!assistants.length) throw new Error("当前账号暂无助手");
        if (!element("assistant").value) element("assistant").value = assistants[0].assistantConfigId;
        select.value = element("assistant").value;
        updateLinks();
        element("status").textContent = "已读取 " + assistants.length + " 个助手";
    }));
    element("assistant-list").addEventListener("change", () => {
        element("assistant").value = element("assistant-list").value;
        updateLinks();
    });
    element("assistant").addEventListener("input", updateLinks);
    element("login").addEventListener("click", () => run(async () => {
        await authenticate();
        await authManager.login();
    }));
    updateLinks();
})();
