(function () {
    "use strict";

    const messages = {
        "zh-CN": {
            signedOut: "尚未登录", signedIn: "已登录：{account}", login: "统一登录", localLogin: "本地测试登录", management: "SCHEDULER MANAGEMENT", title: "调度任务管理",
            subtitle: "在同一个工作台查看运行状态、管理计划并追踪每次执行。", loading: "正在读取状态", refresh: "刷新", persistent: "已持久化", inMemory: "内存存储",
            online: "运行中", standby: "已暂停", shutdown: "已停止", notAvailable: "不可用", store: "持久化存储", jobs: "任务", triggers: "触发器", running: "执行中",
            overview: "总览", calendars: "日历", history: "执行历史", pauseAll: "暂停全部", resumeAll: "恢复调度", activity: "ACTIVITY", runningNow: "正在运行",
            job: "任务", trigger: "触发器", started: "开始时间", runId: "运行标识", noRunning: "当前没有运行中的任务。", scopeNote: "Quartz 只负责调度扫描任务。业务状态、租约和重试仍由原有服务保存。",
            registry: "REGISTRY", allJobs: "全部任务", searchJobs: "搜索任务", newJob: "新建任务", jobName: "任务名称", type: "类型", description: "说明", status: "状态", actions: "操作",
            emptyJobs: "没有符合条件的任务。", filterJobStatus: "按任务状态筛选", filterTriggerStatus: "按触发器状态筛选", allStatuses: "全部状态", stateActive: "运行中", stateComplete: "已完成", stateError: "错误", stateBlocked: "阻塞", stateMixed: "状态混合", stateUnscheduled: "未安排", schedules: "SCHEDULES", allTriggers: "全部触发计划", searchTriggers: "搜索触发器", newTrigger: "新建计划", triggerName: "触发器名称",
            schedule: "计划", timezone: "时区", nextRun: "下次运行", emptyTriggers: "尚未配置触发计划。", exceptions: "EXCEPTIONS", holidayCalendars: "节假日历", newCalendar: "新建日历",
            emptyCalendars: "尚未创建排除日历。", audit: "AUDIT TRAIL", executionHistory: "执行历史", searchHistory: "搜索历史", search: "搜索", duration: "耗时", errorType: "错误类型",
            emptyHistory: "还没有执行记录。", previous: "上一页", next: "下一页", footer: "本地 Scheduler Owner · Quartz.NET + SQLite", cancel: "取消", save: "保存", confirm: "确认操作",
            paused: "已暂停", active: "已启用", disabledBuiltin: "已禁用", completed: "已完成", succeeded: "成功", failed: "失败", interrupted: "已中断", skipped: "已跳过", cron: "Cron", simple: "Simple", pause: "暂停", resume: "恢复",
            runNow: "立即运行", edit: "编辑", delete: "删除", restore: "恢复默认", noDescription: "无描述", noTriggers: "无触发器", noZone: "—", noDates: "没有排除日期",
            page: "第 {page} 页，共 {pages} 页", confirmDeleteJob: "删除此任务及其所有触发器？此操作无法撤销。", confirmDeleteTrigger: "删除此计划？此操作无法撤销。",
            confirmDeleteCalendar: "删除此日历？仍被触发器使用时无法删除。", jobPause: "暂停此任务的所有触发计划？", jobResume: "恢复此任务的所有触发计划？",
            pauseScheduler: "暂停 Scheduler 上所有触发计划？", resumeScheduler: "恢复 Scheduler 上所有触发计划？", runQuestion: "立即触发此任务？", confirmTitle: "确认此操作",
            jobCreated: "任务已创建。", triggerSaved: "触发计划已保存。", calendarCreated: "日历已创建。", saved: "已保存。", deleted: "已删除。", pausedToast: "已暂停。", resumedToast: "已恢复。",
            triggered: "任务已触发。", restored: "内置任务已恢复。", forbidden: "当前账号不在 Quartz 管理白名单中。", ownerError: "此实例不是 Scheduler Owner，管理接口不可用。",
            loadError: "无法读取管理数据。", error: "操作失败：", accountError: "登录组件尚未就绪。", choose: "请选择", jobGroup: "任务分组", jobType: "任务类型",
            reliable: "可靠任务扫描", survey: "调查恢复扫描", autoClose: "自动结束接待扫描", registeredType: "选择已注册类型", triggerGroup: "触发器分组", relatedJob: "关联任务",
            scheduleType: "计划类型", expression: "Cron 表达式", interval: "重复间隔（秒）", repeatCount: "重复次数（0 为单次）", misfire: "错过执行策略", start: "开始时间",
            end: "结束时间（可选）", calendar: "排除日历（可选）", noCalendar: "不使用日历", timezoneHint: "Cron 会依据所选时区计算夏令时和下次时间。",
            intervalHint: "允许 1 秒至 365 天。", doNothing: "DoNothing · 跳过错过的执行", fireProceed: "FireAndProceed · 立即执行一次", ignore: "IgnoreMisfires · 按计划补跑",
            nextCount: "NextWithRemainingCount · 跳到下一次", nowCount: "NowWithRemainingCount · 现在执行", calendarName: "日历名称", calendarZone: "日历时区",
            dates: "排除日期（每行 YYYY-MM-DD）", datesHint: "最多 1000 项。每个日期都会从引用此日历的计划中排除。", noCalendarType: "此日历类型只读。",
            calendarNameError: "请输入日历名称。", noJobs: "请先创建一个任务。", notFound: "未找到此项目。", unknown: "未知", confirmRequired: "请确认此操作。", requestError: "请求未完成"
        },
        en: {
            signedOut: "Not signed in", signedIn: "Signed in: {account}", login: "Sign in", localLogin: "Local test sign-in", management: "SCHEDULER MANAGEMENT", title: "Scheduled jobs",
            subtitle: "Review scheduler health, manage plans, and trace each execution from one workspace.", loading: "Loading status", refresh: "Refresh", persistent: "Persistent", inMemory: "In-memory",
            online: "Running", standby: "Paused", shutdown: "Stopped", notAvailable: "Unavailable", store: "Persistence", jobs: "Jobs", triggers: "Triggers", running: "Running",
            overview: "Overview", calendars: "Calendars", history: "Execution history", pauseAll: "Pause all", resumeAll: "Resume scheduler", activity: "ACTIVITY", runningNow: "Running now",
            job: "Job", trigger: "Trigger", started: "Started", runId: "Run ID", noRunning: "No jobs are running right now.", scopeNote: "Quartz schedules background scans. Business state, leases, and retries remain in existing services.",
            registry: "REGISTRY", allJobs: "All jobs", searchJobs: "Search jobs", newJob: "New job", jobName: "Job name", type: "Type", description: "Description", status: "Status", actions: "Actions",
            emptyJobs: "No jobs match this search.", filterJobStatus: "Filter jobs by status", filterTriggerStatus: "Filter triggers by status", allStatuses: "All statuses", stateActive: "Active", stateComplete: "Complete", stateError: "Error", stateBlocked: "Blocked", stateMixed: "Mixed", stateUnscheduled: "Unscheduled", schedules: "SCHEDULES", allTriggers: "All trigger plans", searchTriggers: "Search triggers", newTrigger: "New plan", triggerName: "Trigger name",
            schedule: "Schedule", timezone: "Time zone", nextRun: "Next run", emptyTriggers: "No trigger plans are configured.", exceptions: "EXCEPTIONS", holidayCalendars: "Holiday calendars", newCalendar: "New calendar",
            emptyCalendars: "No exclusion calendars have been created.", audit: "AUDIT TRAIL", executionHistory: "Execution history", searchHistory: "Search history", search: "Search", duration: "Duration", errorType: "Error type",
            emptyHistory: "No executions have been recorded yet.", previous: "Previous", next: "Next", footer: "Local Scheduler Owner · Quartz.NET + SQLite", cancel: "Cancel", save: "Save", confirm: "Confirm",
            paused: "Paused", active: "Active", disabledBuiltin: "Disabled", completed: "Complete", succeeded: "Succeeded", failed: "Failed", interrupted: "Interrupted", skipped: "Skipped", cron: "Cron", simple: "Simple", pause: "Pause", resume: "Resume",
            runNow: "Run now", edit: "Edit", delete: "Delete", restore: "Restore defaults", noDescription: "No description", noTriggers: "No triggers", noZone: "—", noDates: "No excluded dates",
            page: "Page {page} of {pages}", confirmDeleteJob: "Delete this job and all of its triggers? This cannot be undone.", confirmDeleteTrigger: "Delete this plan? This cannot be undone.",
            confirmDeleteCalendar: "Delete this calendar? It cannot be deleted while triggers use it.", jobPause: "Pause all trigger plans for this job?", jobResume: "Resume all trigger plans for this job?",
            pauseScheduler: "Pause all scheduler triggers?", resumeScheduler: "Resume all scheduler triggers?", runQuestion: "Trigger this job now?", confirmTitle: "Confirm this action",
            jobCreated: "Job created.", triggerSaved: "Trigger plan saved.", calendarCreated: "Calendar created.", saved: "Saved.", deleted: "Deleted.", pausedToast: "Paused.", resumedToast: "Resumed.",
            triggered: "Job triggered.", restored: "Built-in job restored.", forbidden: "Your account is not on the Quartz administrator allowlist.", ownerError: "This instance is not the Scheduler Owner; management APIs are unavailable.",
            loadError: "Could not load scheduler data.", error: "Action failed: ", accountError: "Sign-in component is not ready.", choose: "Choose…", jobGroup: "Job group", jobType: "Job type",
            reliable: "Reliable task scan", survey: "Survey recovery scan", autoClose: "Automatic reception close scan", registeredType: "Select a registered type", triggerGroup: "Trigger group", relatedJob: "Related job",
            scheduleType: "Schedule type", expression: "Cron expression", interval: "Repeat interval (seconds)", repeatCount: "Repeat count (0 runs once)", misfire: "Misfire policy", start: "Start time",
            end: "End time (optional)", calendar: "Exclusion calendar (optional)", noCalendar: "No calendar", timezoneHint: "Cron uses this zone for daylight saving and the next run time.",
            intervalHint: "Allowed range: 1 second to 365 days.", doNothing: "DoNothing · Skip missed executions", fireProceed: "FireAndProceed · Fire once now", ignore: "IgnoreMisfires · Fire according to schedule",
            nextCount: "NextWithRemainingCount · Skip to next", nowCount: "NowWithRemainingCount · Fire now", calendarName: "Calendar name", calendarZone: "Calendar time zone",
            dates: "Excluded dates (one YYYY-MM-DD per line)", datesHint: "Up to 1,000 dates. Each is excluded from plans using this calendar.", noCalendarType: "This calendar type is read-only.",
            calendarNameError: "Enter a calendar name.", noJobs: "Create a job first.", notFound: "This item was not found.", unknown: "Unknown", confirmRequired: "Confirm this action.", requestError: "The request could not be completed"
        }
    };

    const state = { language: localStorage.getItem("quartz-dashboard-language") || "zh-CN", jobs: [], builtins: [], triggers: [], calendars: [], history: [], historyPage: 1, historyTotal: 0, dialogSave: null };
    const id = (value) => document.getElementById(value);
    const tr = (key, values = {}) => Object.entries(values).reduce((text, [name, value]) => text.replaceAll(`{${name}}`, String(value)), (messages[state.language] || messages["zh-CN"])[key] || messages["zh-CN"][key] || key);
    const esc = (value) => String(value ?? "").replace(/[&<>"']/g, (character) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[character]);
    const date = (value) => value ? new Intl.DateTimeFormat(state.language === "en" ? "en" : "zh-CN", { dateStyle: "medium", timeStyle: "short" }).format(new Date(value)) : "—";
    const typeName = (value) => ({ "reliable-task-dispatch": tr("reliable"), "survey-recovery": tr("survey"), "auto-close": tr("autoClose") })[value] || value;

    function language(value) {
        state.language = value === "en" ? "en" : "zh-CN";
        localStorage.setItem("quartz-dashboard-language", state.language);
        document.documentElement.lang = state.language;
        id("language-select").value = state.language;
        document.querySelectorAll("[data-i18n]").forEach((element) => element.textContent = tr(element.dataset.i18n));
        document.querySelectorAll("[data-i18n-placeholder]").forEach((element) => element.placeholder = tr(element.dataset.i18nPlaceholder));
        document.querySelectorAll("[data-i18n-aria-label]").forEach((element) => element.setAttribute("aria-label", tr(element.dataset.i18nAriaLabel)));
        id("login-button").textContent = window.LOCAL_AUTH_CONFIG?.enabled ? tr("localLogin") : tr("login");
        renderAll();
    }

    async function authorization() {
        const manager = typeof authManager !== "undefined" ? authManager : null;
        if (!manager?.getToken) throw new Error(tr("accountError"));
        const value = await manager.getToken();
        const header = manager.getAuthorizationHeader(value);
        if (!header) throw new Error(tr("accountError"));
        return header;
    }

    async function api(path, options = {}) {
        const headers = new Headers(options.headers || {});
        headers.set("Authorization", await authorization());
        if (options.body !== undefined) headers.set("Content-Type", "application/json");
        const response = await fetch("/api/quartz" + path, { ...options, headers, cache: "no-store" });
        if (response.status === 204) return null;
        const result = await response.json().catch(() => ({}));
        if (!response.ok) { const error = new Error(`${tr("requestError")} (${result.code || response.status})`); error.status = response.status; throw error; }
        return result;
    }

    function toast(message, failed = false) {
        const node = document.createElement("div"); node.className = "toast" + (failed ? " error" : ""); node.textContent = message;
        id("toast-region").appendChild(node); setTimeout(() => node.remove(), 3800);
    }
    function fail(error) {
        toast(error.status === 403 ? tr("forbidden") : error.status === 503 ? tr("ownerError") : error.message || tr("loadError"), true);
        if (error.status === 401) id("account-state").textContent = tr("signedOut");
    }
    function action(label, callback, danger = false) {
        const button = document.createElement("button"); button.type = "button"; button.className = "button " + (danger ? "button-danger-quiet" : "button-quiet"); button.textContent = label;
        button.addEventListener("click", callback); return button;
    }
    async function confirm(message) {
        id("confirm-title").textContent = tr("confirmTitle"); id("confirm-message").textContent = message;
        const dialog = id("confirm-dialog"); dialog.showModal();
        return new Promise((resolve) => dialog.addEventListener("close", () => resolve(dialog.returnValue === "default"), { once: true }));
    }
    async function safeRun(callback) { try { await callback(); } catch (error) { fail(error); } }

    async function refreshAll() {
        try {
            const jobStatus = id("job-state-filter")?.value || "";
            const triggerStatus = id("trigger-state-filter")?.value || "";
            const jobsPath = "/jobs" + (jobStatus ? `?status=${encodeURIComponent(jobStatus)}` : "");
            const triggersPath = "/triggers" + (triggerStatus ? `?status=${encodeURIComponent(triggerStatus)}` : "");
            const [scheduler, jobs, builtins, triggers, calendars] = await Promise.all([api("/scheduler"), api(jobsPath), api("/jobs/builtins"), api(triggersPath), api("/calendars")]);
            state.scheduler = scheduler; state.jobs = jobs; state.builtins = builtins; state.triggers = triggers; state.calendars = calendars; state.running = await api("/running");
            renderAll(); await loadHistory(); id("last-updated").textContent = date(new Date().toISOString());
            try {
                const payload = JSON.parse(atob((await authorization()).replace(/^Bearer\s+/i, "").split(".")[1].replace(/-/g, "+").replace(/_/g, "/")));
                id("account-state").textContent = payload.accountId || payload.sub ? tr("signedIn", { account: payload.accountId || payload.sub }) : tr("signedOut");
            } catch (_) { id("account-state").textContent = tr("signedOut"); }
        } catch (error) { id("health-indicator").classList.add("bad"); id("scheduler-status").textContent = tr("notAvailable"); fail(error); }
    }

    function renderScheduler() {
        const value = state.scheduler; if (!value) return;
        id("scheduler-status").textContent = ({ Running: tr("online"), Standby: tr("standby"), Shutdown: tr("shutdown") })[value.status] || value.status;
        id("scheduler-meta").textContent = `${value.schedulerName} · ${value.schedulerInstanceId}`;
        id("health-indicator").classList.toggle("bad", !["Running", "Standby"].includes(value.status));
        id("metric-store").textContent = value.persistent ? tr("persistent") : tr("inMemory");
        id("metric-jobs").textContent = state.jobs.length; id("metric-triggers").textContent = state.triggers.length; id("metric-running").textContent = (state.running || []).length;
        id("pause-all-button").hidden = value.status === "Standby"; id("resume-all-button").hidden = value.status !== "Standby";
    }
    function badge(status) {
        const names = { ACTIVE: tr("stateActive"), NORMAL: tr("active"), WAITING: tr("active"), PAUSED: tr("paused"), COMPLETE: tr("completed"), DISABLED: tr("disabledBuiltin"), UNSCHEDULED: tr("stateUnscheduled"), MIXED: tr("stateMixed"), BLOCKED: tr("stateBlocked"), ERROR: tr("stateError"), SUCCEEDED: tr("succeeded"), FAILED: tr("failed"), INTERRUPTED: tr("interrupted"), VETOED: tr("skipped"), RUNNING: tr("running") };
        const kind = ["ACTIVE", "NORMAL", "WAITING", "SUCCEEDED"].includes(status) ? "success" : ["PAUSED", "RUNNING", "BLOCKED", "MIXED"].includes(status) ? "warning" : ["FAILED", "INTERRUPTED", "ERROR"].includes(status) ? "danger" : "";
        return `<span class="badge ${kind}">${esc(names[status] || status || "—")}</span>`;
    }
    function renderRunning() {
        const values = state.running || []; const body = id("running-table"); body.replaceChildren();
        for (const item of values) { const row = document.createElement("tr"); row.innerHTML = `<td><strong>${esc(item.jobGroup)} / ${esc(item.jobName)}</strong></td><td>${esc(item.triggerGroup)} / ${esc(item.triggerName)}</td><td>${esc(date(item.startedAt))}</td><td><small>${esc(item.fireInstanceId)}</small></td>`; body.appendChild(row); }
        id("running-empty").classList.toggle("visible", values.length === 0); id("metric-running").textContent = values.length;
    }
    function renderJobs() {
        const body = id("jobs-table"); if (!body) return; body.replaceChildren();
        const term = (id("job-search").value || "").trim().toLowerCase();
        const values = state.jobs.filter((item) => `${item.name} ${item.group} ${item.typeId} ${item.description || ""}`.toLowerCase().includes(term));
        const disabled = (id("job-state-filter").value === "" || id("job-state-filter").value === "DISABLED")
            ? state.builtins.filter((item) => `${item.name} ${item.group} ${item.typeId}`.toLowerCase().includes(term)) : [];
        for (const item of values) {
            const row = document.createElement("tr");
            const name = document.createElement("td"); name.innerHTML = `<strong>${esc(item.name)}</strong><small>${esc(item.group)}</small>`;
            const type = document.createElement("td"); type.textContent = typeName(item.typeId);
            const description = document.createElement("td"); description.textContent = item.description || tr("noDescription");
            const triggerCount = document.createElement("td"); triggerCount.textContent = String(item.triggerCount);
            const status = document.createElement("td"); status.innerHTML = badge(item.status);
            const actions = document.createElement("td"); const group = document.createElement("div"); group.className = "cell-actions";
            const key = `/jobs/${encodeURIComponent(item.group)}/${encodeURIComponent(item.name)}`;
            group.append(action(item.status === "PAUSED" ? tr("resume") : tr("pause"), () => safeRun(async () => {
                if (!await confirm(item.status === "PAUSED" ? tr("jobResume") : tr("jobPause"))) return;
                await api(key + (item.status === "PAUSED" ? "/resume" : "/pause"), { method: "POST" }); toast(item.status === "PAUSED" ? tr("resumedToast") : tr("pausedToast")); await refreshAll();
            })));
            group.append(action(tr("runNow"), () => safeRun(async () => {
                if (!await confirm(tr("runQuestion"))) return; await api(key + "/trigger", { method: "POST" }); toast(tr("triggered")); await refreshAll();
            })));
            if (item.group === "system") group.append(action(tr("restore"), () => safeRun(async () => { await api(key + "/restore", { method: "POST" }); toast(tr("restored")); await refreshAll(); })));
            group.append(action(tr("delete"), () => safeRun(async () => {
                if (!await confirm(tr("confirmDeleteJob"))) return; await api(key, { method: "DELETE", body: JSON.stringify({ confirm: true }) }); toast(tr("deleted")); await refreshAll();
            }), true));
            actions.appendChild(group); row.append(name, type, description, triggerCount, status, actions); body.appendChild(row);
        }
        for (const item of disabled) {
            const row = document.createElement("tr");
            const name = document.createElement("td"); name.innerHTML = `<strong>${esc(item.name)}</strong><small>${esc(item.group)}</small>`;
            const type = document.createElement("td"); type.textContent = typeName(item.typeId);
            const description = document.createElement("td"); description.textContent = tr("disabledBuiltin");
            const triggerCount = document.createElement("td"); triggerCount.textContent = "0";
            const status = document.createElement("td"); status.innerHTML = badge("DISABLED");
            const actions = document.createElement("td");
            actions.append(action(tr("restore"), () => safeRun(async () => { await api(`/jobs/${encodeURIComponent(item.group)}/${encodeURIComponent(item.name)}/restore`, { method: "POST" }); toast(tr("restored")); await refreshAll(); })));
            row.append(name, type, description, triggerCount, status, actions); body.appendChild(row);
        }
        id("jobs-empty").classList.toggle("visible", values.length === 0 && disabled.length === 0);
    }

    function renderTriggers() {
        const body = id("triggers-table"); if (!body) return; body.replaceChildren();
        const term = (id("trigger-search").value || "").trim().toLowerCase();
        const values = state.triggers.filter((item) => `${item.name} ${item.group} ${item.jobGroup} ${item.jobName} ${item.schedule} ${item.state}`.toLowerCase().includes(term));
        for (const item of values) {
            const row = document.createElement("tr");
            const name = document.createElement("td"); name.innerHTML = `<strong>${esc(item.name)}</strong><small>${esc(item.group)}</small>`;
            const job = document.createElement("td"); job.textContent = `${item.jobGroup} / ${item.jobName}`;
            const schedule = document.createElement("td"); schedule.innerHTML = `<strong>${esc(item.type.toUpperCase())}</strong><small>${esc(item.schedule)}</small><small>${esc(item.misfirePolicy)}</small>`;
            const zone = document.createElement("td"); zone.textContent = item.timeZoneId || "—";
            const next = document.createElement("td"); next.textContent = date(item.nextFireAt);
            const status = document.createElement("td"); status.innerHTML = badge(item.state.toUpperCase());
            const actions = document.createElement("td"); const group = document.createElement("div"); group.className = "cell-actions";
            const key = `/triggers/${encodeURIComponent(item.group)}/${encodeURIComponent(item.name)}`;
            group.append(action(item.state === "Paused" ? tr("resume") : tr("pause"), () => safeRun(async () => {
                await api(key + (item.state === "Paused" ? "/resume" : "/pause"), { method: "POST" }); toast(item.state === "Paused" ? tr("resumedToast") : tr("pausedToast")); await refreshAll();
            })));
            group.append(action(tr("edit"), () => openTriggerEditor(item)));
            group.append(action(tr("delete"), () => safeRun(async () => {
                if (!await confirm(tr("confirmDeleteTrigger"))) return; await api(key, { method: "DELETE", body: JSON.stringify({ confirm: true }) }); toast(tr("deleted")); await refreshAll();
            }), true));
            actions.appendChild(group); row.append(name, job, schedule, zone, next, status, actions); body.appendChild(row);
        }
        id("triggers-empty").classList.toggle("visible", values.length === 0);
    }

    function renderCalendars() {
        const grid = id("calendar-grid"); if (!grid) return; grid.replaceChildren();
        for (const item of state.calendars) {
            const card = document.createElement("article"); card.className = "calendar-card";
            const title = document.createElement("h3"); title.textContent = item.name;
            const description = document.createElement("p"); description.textContent = `${item.type} · ${item.timeZoneId || "—"}`;
            const dates = document.createElement("div"); dates.className = "date-chips";
            for (const dateValue of item.excludedDates || []) { const chip = document.createElement("span"); chip.className = "date-chip"; chip.textContent = dateValue; dates.appendChild(chip); }
            if (!dates.children.length) { const empty = document.createElement("small"); empty.textContent = tr("noDates"); dates.appendChild(empty); }
            const actions = document.createElement("div"); actions.className = "cell-actions"; actions.style.marginTop = "12px";
            if (item.type === "holiday") actions.append(action(tr("edit"), () => openCalendarEditor(item)));
            else { const hint = document.createElement("small"); hint.textContent = tr("noCalendarType"); actions.appendChild(hint); }
            actions.append(action(tr("delete"), () => safeRun(async () => {
                if (!await confirm(tr("confirmDeleteCalendar"))) return; await api(`/calendars/${encodeURIComponent(item.name)}`, { method: "DELETE", body: JSON.stringify({ confirm: true }) }); toast(tr("deleted")); await refreshAll();
            }), true));
            card.append(title, description, dates, actions); grid.appendChild(card);
        }
        id("calendars-empty").classList.toggle("visible", state.calendars.length === 0);
    }
    function renderHistory() {
        const body = id("history-table"); if (!body) return; body.replaceChildren();
        for (const item of state.history) {
            const row = document.createElement("tr"); row.innerHTML = `<td><strong>${esc(item.jobGroup)} / ${esc(item.jobName)}</strong></td><td>${esc(item.triggerGroup)} / ${esc(item.triggerName)}</td><td>${esc(date(item.startedAt))}</td><td>${esc(item.durationMilliseconds == null ? "—" : item.durationMilliseconds < 1000 ? `${item.durationMilliseconds} ms` : `${(item.durationMilliseconds / 1000).toFixed(1)} s`)}</td><td>${badge(item.state)}</td><td>${esc(item.errorType || "—")}</td>`; body.appendChild(row);
        }
        id("history-empty").classList.toggle("visible", state.history.length === 0);
        const pages = Math.max(1, Math.ceil(state.historyTotal / 25)); id("history-page").textContent = tr("page", { page: state.historyPage, pages });
        id("history-prev").disabled = state.historyPage <= 1; id("history-next").disabled = state.historyPage >= pages;
    }
    function renderAll() { renderScheduler(); renderRunning(); renderJobs(); renderTriggers(); renderCalendars(); renderHistory(); }

    async function loadHistory() {
        const search = encodeURIComponent((id("history-search").value || "").trim());
        const result = await api(`/history?search=${search}&page=${state.historyPage}&pageSize=25`);
        state.history = result.items || []; state.historyTotal = result.total || 0; renderHistory();
    }

    function formField(name, label, value, options = {}) {
        const wrapper = document.createElement("div"); wrapper.className = "field" + (options.full ? " full" : "");
        const labelElement = document.createElement("label"); labelElement.htmlFor = name; labelElement.textContent = label; wrapper.appendChild(labelElement);
        let input;
        if (options.options) { input = document.createElement("select"); for (const optionValue of options.options) { const option = document.createElement("option"); option.value = optionValue.value; option.textContent = optionValue.label; input.appendChild(option); } }
        else if (options.textarea) input = document.createElement("textarea");
        else { input = document.createElement("input"); input.type = options.type || "text"; }
        input.name = name; input.id = name; if (value !== undefined && value !== null) input.value = value;
        if (options.required) input.required = true; if (options.min !== undefined) input.min = options.min; if (options.max !== undefined) input.max = options.max;
        if (options.hint) { const hint = document.createElement("small"); hint.className = "field-hint"; hint.textContent = options.hint; wrapper.append(input, hint); } else wrapper.appendChild(input);
        return wrapper;
    }
    function editDialog(title, fields, save) {
        id("dialog-title").textContent = title; id("dialog-eyebrow").textContent = "QUARTZ SCHEDULER";
        const container = id("dialog-fields"); container.replaceChildren(...fields);
        const dialog = id("editor-dialog");
        state.dialogSave = save;
        dialog.returnValue = "";
        dialog.showModal();
    }

    function bindEditorForm() {
        const dialog = id("editor-dialog"), form = id("editor-form");
        form.addEventListener("click", (event) => {
            const cancel = event.target.closest('button[value="cancel"]');
            if (!cancel) return;
            event.preventDefault(); dialog.close("cancel");
        });
        form.addEventListener("submit", async (event) => {
            if (event.submitter?.value === "cancel") { event.preventDefault(); dialog.close("cancel"); return; }
            event.preventDefault(); if (!form.reportValidity()) return;
            try { await state.dialogSave?.(Object.fromEntries(new FormData(form).entries())); dialog.close(); }
            catch (error) { fail(error); }
        });
    }

    function openJobEditor() {
        editDialog(tr("newJob"), [
            formField("typeId", tr("jobType"), "", { required: true, options: [{ value: "", label: tr("registeredType") }, { value: "reliable-task-dispatch", label: tr("reliable") }, { value: "survey-recovery", label: tr("survey") }, { value: "auto-close", label: tr("autoClose") }] }),
            formField("name", tr("jobName"), "", { required: true }), formField("group", tr("jobGroup"), "manual", { required: true })
        ], async (values) => { await api("/jobs", { method: "POST", body: JSON.stringify(values) }); toast(tr("jobCreated")); await refreshAll(); });
    }

    function localTime(value) {
        if (!value) return ""; const dateValue = new Date(value); return new Date(dateValue.getTime() - dateValue.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
    }
    function openTriggerEditor(existing) {
        if (!state.jobs.length) { toast(tr("noJobs"), true); return; }
        const typeCron = existing?.type === "cron";
        const optionsJobs = state.jobs.map((item) => ({ value: `${item.group}/${item.name}`, label: `${item.group} / ${item.name}` }));
        const calendarOptions = [{ value: "", label: tr("noCalendar") }, ...state.calendars.map((item) => ({ value: item.name, label: item.name }))];
        const fields = [
            formField("jobKey", tr("relatedJob"), existing ? `${existing.jobGroup}/${existing.jobName}` : "", { full: true, required: true, options: [{ value: "", label: tr("choose") }, ...optionsJobs] }),
            formField("name", tr("triggerName"), existing?.name || "", { required: true }), formField("group", tr("triggerGroup"), existing?.group || "manual", { required: true }),
            formField("scheduleType", tr("scheduleType"), typeCron ? "cron" : "simple", { options: [{ value: "cron", label: tr("cron") }, { value: "simple", label: tr("simple") }] }),
            formField("cronExpression", tr("expression"), typeCron ? existing.schedule : "0 0/5 * * * ?", { full: true }),
            formField("timeZoneId", tr("timezone"), existing?.timeZoneId || "Asia/Shanghai", { required: true, hint: tr("timezoneHint") }),
            formField("repeatIntervalSeconds", tr("interval"), existing?.repeatIntervalSeconds ?? 60, { type: "number", min: 1, max: 31536000, hint: tr("intervalHint") }),
            formField("repeatCount", tr("repeatCount"), existing?.repeatCount ?? 0, { type: "number", min: 0, max: 1000000 }),
            formField("misfirePolicy", tr("misfire"), existing?.misfirePolicy || (typeCron ? "DoNothing" : "NextWithRemainingCount"), { options: typeCron ? [
                { value: "DoNothing", label: tr("doNothing") }, { value: "FireAndProceed", label: tr("fireProceed") }, { value: "IgnoreMisfires", label: tr("ignore") }
            ] : [
                { value: "NowWithRemainingCount", label: tr("nowCount") }, { value: "NextWithRemainingCount", label: tr("nextCount") }, { value: "IgnoreMisfires", label: tr("ignore") }
            ] }),
            formField("startAt", tr("start"), existing ? localTime(existing.startAt) : localTime(new Date().toISOString()), { type: "datetime-local" }),
            formField("endAt", tr("end"), localTime(existing?.endAt), { type: "datetime-local" }),
            formField("calendarName", tr("calendar"), existing?.calendarName || "", { options: calendarOptions })
        ];
        const typeSelect = fields[3].querySelector("select"); const policyField = fields[8];
        const updateType = () => {
            const cron = typeSelect.value === "cron"; fields[4].hidden = !cron; fields[5].hidden = !cron; fields[6].hidden = cron; fields[7].hidden = cron;
            const policy = policyField.querySelector("select"), old = policy.value; policy.replaceChildren();
            const list = cron ? [["DoNothing", "doNothing"], ["FireAndProceed", "fireProceed"], ["IgnoreMisfires", "ignore"]] : [["NowWithRemainingCount", "nowCount"], ["NextWithRemainingCount", "nextCount"], ["IgnoreMisfires", "ignore"]];
            for (const [value, label] of list) { const option = document.createElement("option"); option.value = value; option.textContent = tr(label); policy.appendChild(option); }
            policy.value = list.some(([value]) => value === old) ? old : list[0][0];
        };
        typeSelect.addEventListener("change", updateType); updateType();
        editDialog(existing ? tr("edit") : tr("newTrigger"), fields, async (values) => {
            const [jobGroup, jobName] = values.jobKey.split("/", 2);
            const request = {
                jobGroup, jobName, scheduleType: values.scheduleType, cronExpression: values.scheduleType === "cron" ? values.cronExpression : null,
                timeZoneId: values.scheduleType === "cron" ? values.timeZoneId : null,
                repeatIntervalSeconds: values.scheduleType === "simple" ? Number(values.repeatIntervalSeconds) : null,
                repeatCount: values.scheduleType === "simple" ? Number(values.repeatCount) : null, misfirePolicy: values.misfirePolicy,
                startAt: values.startAt ? new Date(values.startAt).toISOString() : new Date().toISOString(),
                endAt: values.endAt ? new Date(values.endAt).toISOString() : null, calendarName: values.calendarName || null
            };
            await api(`/triggers/${encodeURIComponent(values.group)}/${encodeURIComponent(values.name)}`, { method: "PUT", body: JSON.stringify(request) });
            toast(tr("triggerSaved")); await refreshAll();
        });
    }

    function openCalendarEditor(existing) {
        const fields = [
            formField("name", tr("calendarName"), existing?.name || "", { full: true, required: true }),
            formField("timeZoneId", tr("calendarZone"), existing?.timeZoneId || "Asia/Shanghai", { required: true }),
            formField("excludedDates", tr("dates"), (existing?.excludedDates || []).join("\n"), { textarea: true, full: true, hint: tr("datesHint") })
        ];
        editDialog(existing ? tr("edit") : tr("newCalendar"), fields, async (values) => {
            const name = values.name.trim(); if (!name) throw new Error(tr("calendarNameError"));
            const excludedDates = values.excludedDates.split(/[\r\n,;]+/).map((value) => value.trim()).filter(Boolean);
            const method = existing ? "PUT" : "POST";
            await api(`/calendars/${encodeURIComponent(name)}`, { method, body: JSON.stringify({ timeZoneId: values.timeZoneId, excludedDates }) });
            toast(existing ? tr("saved") : tr("calendarCreated")); await refreshAll();
        });
    }

    function bind() {
        bindEditorForm();
        id("language-select").addEventListener("change", (event) => language(event.target.value));
        id("login-button").addEventListener("click", () => safeRun(async () => {
            await authManager.login();
            await refreshAll();
        }));
        id("refresh-button").addEventListener("click", () => safeRun(refreshAll));
        id("tabs").addEventListener("click", (event) => {
            const tab = event.target.closest("[data-panel]"); if (!tab) return;
            document.querySelectorAll(".tab").forEach((item) => item.classList.toggle("active", item === tab));
            document.querySelectorAll(".panel").forEach((item) => item.classList.toggle("active", item.dataset.view === tab.dataset.panel));
        });
        id("job-search").addEventListener("input", renderJobs); id("trigger-search").addEventListener("input", renderTriggers);
        id("job-state-filter").addEventListener("change", () => safeRun(refreshAll)); id("trigger-state-filter").addEventListener("change", () => safeRun(refreshAll));
        id("create-job-button").addEventListener("click", openJobEditor);
        id("create-trigger-button").addEventListener("click", () => openTriggerEditor());
        id("create-calendar-button").addEventListener("click", () => openCalendarEditor());
        id("history-search-button").addEventListener("click", () => { state.historyPage = 1; safeRun(loadHistory); });
        id("history-search").addEventListener("keydown", (event) => { if (event.key === "Enter") { state.historyPage = 1; safeRun(loadHistory); } });
        id("history-prev").addEventListener("click", () => { state.historyPage = Math.max(1, state.historyPage - 1); safeRun(loadHistory); });
        id("history-next").addEventListener("click", () => { state.historyPage++; safeRun(loadHistory); });
        id("pause-all-button").addEventListener("click", () => safeRun(async () => { if (!await confirm(tr("pauseScheduler"))) return; await api("/scheduler/pause", { method: "POST" }); toast(tr("pausedToast")); await refreshAll(); }));
        id("resume-all-button").addEventListener("click", () => safeRun(async () => { if (!await confirm(tr("resumeScheduler"))) return; await api("/scheduler/resume", { method: "POST" }); toast(tr("resumedToast")); await refreshAll(); }));
    }

    bind(); language(state.language); void refreshAll();
    window.AUTH_SCRIPTS_READY?.then(() => {
        id("login-button").textContent = window.LOCAL_AUTH_CONFIG?.enabled ? tr("localLogin") : tr("login");
    });
    window.setInterval(() => { if (document.visibilityState === "visible") void refreshAll(); }, 30_000);
})();
