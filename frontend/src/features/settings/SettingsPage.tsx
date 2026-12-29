import { useCallback, useEffect, useState } from "react";
import type { FormEvent } from "react";
import {
    CalendarDays,
    Check,
    CircleAlert,
    Clock3,
    Plus,
    RefreshCw,
    Save,
    Search,
    Trash2,
    UsersRound,
} from "lucide-react";
import { post, put, request } from "@/shared/api/client";
import type { Assistant, Calendar, CalendarSlot, Group, Routing } from "@/shared/types/customer-service";
import ChatNotifications from "@/features/settings/components/ChatNotifications";

function normalizeKeywords(groups: Group[]): Group[] {
    return groups.map((group) => ({
        ...group,
        matchKeywords: group.matchKeywords.map((word) => word.trim()).filter(Boolean),
        excludedKeywords: group.excludedKeywords.map((word) => word.trim()).filter(Boolean),
    }));
}

export default function Settings({ assistant }: { assistant: Assistant }) {
    const assistantId = assistant.assistantConfigId || assistant.configId || assistant.id;
    const [routing, setRouting] = useState<Routing | null>(null);
    const [notificationGroups, setNotificationGroups] = useState<Group[]>([]);
    const [routeReplacements, setRouteReplacements] = useState<Record<string, string>>({});
    const [calendar, setCalendar] = useState<Calendar | null>(null);
    const [selectedGroupIds, setSelectedGroupIds] = useState<string[]>([]);
    const [defaultGroupId, setDefaultGroupId] = useState("");
    const [directoryGroups, setDirectoryGroups] = useState<{ id: string; name: string }[]>([]);
    const [directoryGroupId, setDirectoryGroupId] = useState("");
    const [directoryAccounts, setDirectoryAccounts] = useState<{ accountId: string; displayName: string }[]>([]);
    const [selectedAccount, setSelectedAccount] = useState("");
    const [targetGroupId, setTargetGroupId] = useState("");
    const [directorySearch, setDirectorySearch] = useState("");
    const [overrideDate, setOverrideDate] = useState("");
    const [overrideOpen, setOverrideOpen] = useState(false);
    const [previewText, setPreviewText] = useState("");
    const [previewResult, setPreviewResult] = useState("");
    const [loading, setLoading] = useState(true);
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState("");
    const [notice, setNotice] = useState("");

    const load = useCallback(async () => {
        setLoading(true);
        try {
            const [routingState, calendarState] = await Promise.all([
                request<Routing>(`/customer-service/configuration`),
                request<Calendar>(`/customer-service/configuration/calendar`),
            ]);
            setRouting(routingState);
            setNotificationGroups(routingState.groups);
            setRouteReplacements({});
            setCalendar({
                ...calendarState,
                workingDays: calendarState.workingDays?.length ? calendarState.workingDays : [1, 2, 3, 4, 5],
                slots: calendarState.slots?.length
                    ? calendarState.slots
                    : [{ opens: calendarState.opens || "10:00", closes: calendarState.closes || "17:00" }],
            });
            const existing = routingState.routes.find((item) => item.assistantConfigId === assistantId);
            const available = routingState.groups
                .filter((group) => group.enabled && group.members.length > 0)
                .map((group) => group.id);
            const assigned = existing?.groupIds.filter((id) => available.includes(id)) ?? [];
            setSelectedGroupIds(assigned);
            setDefaultGroupId(
                existing?.defaultGroupId && assigned.includes(existing.defaultGroupId)
                    ? existing.defaultGroupId
                    : assigned[0] || "",
            );
            setTargetGroupId(routingState.groups[0]?.id || "");
            setError("");
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "配置读取失败");
        } finally {
            setLoading(false);
        }
    }, [assistantId]);

    useEffect(() => {
        void load();
    }, [load]);

    const loadDirectoryGroups = async () => {
        setSaving(true);
        try {
            const query = new URLSearchParams({ limit: "100" });
            if (directorySearch.trim()) query.set("keyword", directorySearch.trim());
            const result = await request<{ groups: { id: string; name: string }[]; status: string }>(
                `/customer-service/configuration/directory/groups?${query}`,
            );
            if (result.status !== "READY") throw new Error("用户中心人员组目录暂不可用。");
            setDirectoryGroups(result.groups || []);
            setDirectoryGroupId(result.groups?.[0]?.id || "");
            setDirectoryAccounts([]);
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "人员组目录读取失败");
        } finally {
            setSaving(false);
        }
    };

    const loadAccounts = async () => {
        if (!directoryGroupId) return;
        setSaving(true);
        try {
            const query = new URLSearchParams({ groupId: directoryGroupId, limit: "50" });
            const result = await request<{ candidates: { accountId: string; displayName: string }[]; status: string }>(
                `/customer-service/configuration/directory/accounts?${query}`,
            );
            if (result.status !== "READY") throw new Error("所选人员组暂时无法读取账号。");
            setDirectoryAccounts(result.candidates || []);
            setSelectedAccount(result.candidates?.[0]?.accountId || "");
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "人员候选读取失败");
        } finally {
            setSaving(false);
        }
    };

    const updateGroup = (index: number, patch: Partial<Group>) => {
        setRouting((current) =>
            current
                ? {
                      ...current,
                      groups: current.groups.map((group, i) => (i === index ? { ...group, ...patch } : group)),
                  }
                : current,
        );
    };

    const addMember = () => {
        if (!routing || !selectedAccount) return;
        const candidate = directoryAccounts.find((item) => item.accountId === selectedAccount);
        const groupIndex = routing.groups.findIndex((item) => item.id === targetGroupId);
        if (!candidate || groupIndex < 0) return;
        const group = routing.groups[groupIndex];
        if (group.members.some((item) => item.accountId === candidate.accountId)) return;
        updateGroup(groupIndex, { members: [...group.members, candidate] });
    };

    const addGroup = () => {
        if (!routing) return;
        const id = `group_${crypto.randomUUID().replaceAll("-", "")}`;
        const group: Group = {
            id,
            name: "新客服组",
            description: "",
            enabled: true,
            matchMode: "ANY",
            matchKeywords: [],
            excludedKeywords: [],
            aiInstructions: "",
            members: [],
        };
        setRouting({ ...routing, groups: [...routing.groups, group] });
        setTargetGroupId(id);
    };

    const toggleGroupRoute = (groupId: string, selected: boolean) => {
        const next = selected
            ? [...new Set([...selectedGroupIds, groupId])]
            : selectedGroupIds.filter((id) => id !== groupId);
        setSelectedGroupIds(next);
        if (!next.includes(defaultGroupId)) setDefaultGroupId(next[0] || "");
    };

    const availableGroups = routing?.groups.filter((group) => group.enabled && group.members.length > 0) ?? [];
    const availableIds = new Set(availableGroups.map((group) => group.id));
    const affectedRoutes =
        routing?.routes.filter(
            (route) => route.assistantConfigId !== assistantId && route.groupIds.some((id) => !availableIds.has(id)),
        ) ?? [];

    const saveRouting = async (event: FormEvent) => {
        event.preventDefault();
        if (!routing) return;
        setSaving(true);
        setError("");
        try {
            const availableGroupIds = selectedGroupIds.filter((id) => availableIds.has(id));
            const routes: Routing["routes"] = [];
            for (const route of routing.routes.filter((item) => item.assistantConfigId !== assistantId)) {
                const groupIds = route.groupIds.filter((id) => availableIds.has(id));
                if (groupIds.includes(route.defaultGroupId)) {
                    routes.push({ ...route, groupIds });
                    continue;
                }
                const replacement = routeReplacements[route.assistantConfigId];
                if (groupIds.length === 0 && replacement === "STOP_HANDOFF") continue;
                if (!availableIds.has(replacement) || (groupIds.length > 0 && !groupIds.includes(replacement))) {
                    throw new Error(`请为助手 ${route.assistantConfigId} 选择替代默认组，或明确停止其人工接待。`);
                }
                routes.push({
                    ...route,
                    groupIds: groupIds.length > 0 ? groupIds : [replacement],
                    defaultGroupId: replacement,
                });
            }
            if (availableGroupIds.length > 0) {
                routes.push({
                    assistantConfigId: assistantId,
                    groupIds: availableGroupIds,
                    defaultGroupId: availableGroupIds.includes(defaultGroupId) ? defaultGroupId : availableGroupIds[0],
                });
            }
            const result = await put<Routing>(`/customer-service/configuration`, {
                version: routing.version,
                groups: normalizeKeywords(routing.groups),
                routes,
            });
            setRouting(result);
            setNotificationGroups(result.groups);
            setRouteReplacements({});
            setSelectedGroupIds(availableGroupIds);
            setDefaultGroupId(
                result.routes.find((route) => route.assistantConfigId === assistantId)?.defaultGroupId || "",
            );
            setNotice("分组与助手路由已保存。");
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "配置保存失败，请刷新后核对版本");
        } finally {
            setSaving(false);
        }
    };

    const saveCalendar = async (event: FormEvent) => {
        event.preventDefault();
        if (!calendar) return;
        setSaving(true);
        setError("");
        try {
            const result = await post<Calendar>(`/customer-service/configuration/calendar`, calendar);
            setCalendar(result);
            setNotice("营业日历已保存，新等待周期将使用此规则。");
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "营业日历保存失败，请检查业务版本");
        } finally {
            setSaving(false);
        }
    };

    const addOverride = () => {
        if (!calendar || !overrideDate) return;
        setCalendar({ ...calendar, overrides: { ...calendar.overrides, [overrideDate]: overrideOpen } });
        setOverrideDate("");
    };

    const toggleWorkingDay = (day: number) => {
        if (!calendar) return;
        const workingDays = calendar.workingDays.includes(day)
            ? calendar.workingDays.filter((value) => value !== day)
            : [...calendar.workingDays, day].sort((left, right) => left - right);
        setCalendar({ ...calendar, workingDays });
    };

    const updateSlot = (index: number, patch: Partial<CalendarSlot>) => {
        if (!calendar) return;
        setCalendar({
            ...calendar,
            slots: calendar.slots.map((slot, slotIndex) => (slotIndex === index ? { ...slot, ...patch } : slot)),
        });
    };

    const addSlot = () => {
        if (!calendar || calendar.slots.length >= 8) return;
        const toMinutes = (value: string) => {
            const [hours, minutes] = value.split(":").map(Number);
            return hours * 60 + minutes;
        };
        const formatTime = (value: number) =>
            `${String(Math.floor(value / 60)).padStart(2, "0")}:${String(value % 60).padStart(2, "0")}`;
        const slots = [...calendar.slots].sort((left, right) => toMinutes(left.opens) - toMinutes(right.opens));
        let cursor = 0;
        let next: CalendarSlot | null = null;
        for (const slot of slots) {
            const opens = toMinutes(slot.opens);
            if (opens - cursor >= 60) {
                next = { opens: formatTime(cursor), closes: formatTime(cursor + 60) };
                break;
            }
            cursor = Math.max(cursor, toMinutes(slot.closes));
        }
        if (!next && 1440 - cursor >= 60) {
            next = { opens: formatTime(cursor), closes: formatTime(cursor + 60) };
        }
        if (!next) {
            setError("现有营业时段之间没有可添加的一小时时段，请先调整已有时段。");
            return;
        }
        setError("");
        setCalendar({ ...calendar, slots: [...calendar.slots, next] });
    };

    const preview = async () => {
        setSaving(true);
        try {
            const result = await post<{
                groupId: string;
                groupName: string;
                confidence: number;
                source: string;
                usedDefaultGroup: boolean;
                configVersion: number;
            }>(`/customer-service/configuration/preview`, {
                assistantConfigId: assistantId,
                context: previewText,
                groups: routing ? normalizeKeywords(routing.groups) : [],
                route: {
                    assistantConfigId: assistantId,
                    groupIds: selectedGroupIds,
                    defaultGroupId,
                },
            });
            setPreviewResult(
                `${result.groupName} · ${result.source} · ${Math.round(result.confidence * 100)}% 置信度${result.usedDefaultGroup ? " · 使用默认组" : ""}`,
            );
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "路由预览失败");
        } finally {
            setSaving(false);
        }
    };

    return (
        <main className="agent-page settings-page">
            <div className="agent-page-header">
                <div>
                    <p className="eyebrow">SERVICE OPERATIONS / CONFIGURATION</p>
                    <h1>分组与营业时间</h1>
                    <p className="page-subtitle">动态维护客服组、关键词和 AI 分配规则，并设置在线等待日历。</p>
                </div>
                <button className="button button--quiet" type="button" onClick={() => void load()} disabled={loading}>
                    <RefreshCw size={15} className={loading ? "spin" : ""} />
                    重新加载
                </button>
            </div>
            {error && (
                <div className="page-alert" role="alert">
                    <CircleAlert size={15} />
                    {error}
                    <button className="icon-button" type="button" onClick={() => setError("")}>
                        ×
                    </button>
                </div>
            )}
            {notice && (
                <div className="page-success">
                    <Check size={15} />
                    {notice}
                </div>
            )}
            {loading || !routing || !calendar ? (
                <div className="settings-loading">
                    <span className="loader" />
                    正在读取组织配置
                </div>
            ) : (
                <div className="settings-grid">
                    <form className="settings-section settings-section--routing" onSubmit={saveRouting}>
                        <div className="settings-section-heading">
                            <span className="settings-heading-icon settings-heading-icon--teal">
                                <UsersRound size={18} />
                            </span>
                            <div>
                                <h2>接待组与助手路由</h2>
                                <span>
                                    整体版本 {routing.version} · {assistant.name}
                                </span>
                            </div>
                        </div>
                        <div className="group-grid">
                            {routing.groups.map((group, index) => (
                                <article
                                    className={`dynamic-group-card${group.enabled ? "" : " dynamic-group-card--archived"}`}
                                    key={group.id}
                                >
                                    <div className="dynamic-group-heading">
                                        <label className="dynamic-group-route">
                                            <input
                                                type="checkbox"
                                                checked={selectedGroupIds.includes(group.id)}
                                                disabled={!group.enabled || group.members.length === 0}
                                                onChange={(event) => toggleGroupRoute(group.id, event.target.checked)}
                                            />
                                            此助手可分配给该组
                                        </label>
                                        <label className="dynamic-group-status">
                                            <input
                                                type="checkbox"
                                                checked={group.enabled}
                                                onChange={(event) => {
                                                    updateGroup(index, { enabled: event.target.checked });
                                                    if (!event.target.checked) toggleGroupRoute(group.id, false);
                                                }}
                                            />
                                            {group.enabled ? "接单中" : "已停止接单"}
                                        </label>
                                    </div>
                                    <div className="dynamic-group-fields">
                                        <label>
                                            分组名称
                                            <input
                                                value={group.name}
                                                maxLength={128}
                                                onChange={(event) => updateGroup(index, { name: event.target.value })}
                                            />
                                        </label>
                                        <label>
                                            职责说明
                                            <input
                                                value={group.description}
                                                maxLength={500}
                                                onChange={(event) =>
                                                    updateGroup(index, { description: event.target.value })
                                                }
                                                placeholder="说明这个组负责处理什么问题"
                                            />
                                        </label>
                                        <label>
                                            关键词匹配方式
                                            <select
                                                value={group.matchMode}
                                                onChange={(event) =>
                                                    updateGroup(index, {
                                                        matchMode: event.target.value as Group["matchMode"],
                                                    })
                                                }
                                            >
                                                <option value="ANY">命中任意关键词</option>
                                                <option value="ALL">命中全部关键词</option>
                                            </select>
                                        </label>
                                        <label>
                                            匹配词（每行一个）
                                            <textarea
                                                rows={3}
                                                maxLength={6500}
                                                value={group.matchKeywords.join("\n")}
                                                onChange={(event) =>
                                                    updateGroup(index, {
                                                        matchKeywords: event.target.value.split(/\r?\n/),
                                                    })
                                                }
                                                placeholder="例如：发票\n开票\n账单"
                                            />
                                        </label>
                                        <label>
                                            排除词（每行一个）
                                            <textarea
                                                rows={3}
                                                maxLength={6500}
                                                value={group.excludedKeywords.join("\n")}
                                                onChange={(event) =>
                                                    updateGroup(index, {
                                                        excludedKeywords: event.target.value.split(/\r?\n/),
                                                    })
                                                }
                                                placeholder="例如：招聘"
                                            />
                                        </label>
                                        <label className="dynamic-group-ai-instructions">
                                            大模型识别说明
                                            <textarea
                                                rows={4}
                                                maxLength={4000}
                                                value={group.aiInstructions}
                                                onChange={(event) =>
                                                    updateGroup(index, { aiInstructions: event.target.value })
                                                }
                                                placeholder="描述该组处理范围、边界和典型问题；模型只能从当前助手可用组中选择。"
                                            />
                                        </label>
                                    </div>
                                    <div className="dynamic-group-members">
                                        <strong>客服成员 · {group.members.length}</strong>
                                        <div className="member-list">
                                            {group.members.map((member) => (
                                                <span className="member-chip" key={member.accountId}>
                                                    <span className="member-avatar">
                                                        {member.displayName.slice(0, 1)}
                                                    </span>
                                                    {member.displayName}
                                                    <small>{member.accountId}</small>
                                                    <button
                                                        type="button"
                                                        title="移除成员"
                                                        aria-label={`移除 ${member.displayName}`}
                                                        onClick={() =>
                                                            updateGroup(index, {
                                                                members: group.members.filter(
                                                                    (item) => item.accountId !== member.accountId,
                                                                ),
                                                            })
                                                        }
                                                    >
                                                        <Trash2 size={13} />
                                                    </button>
                                                </span>
                                            ))}
                                            {group.members.length === 0 && (
                                                <span className="empty-members">尚未关联客服账号</span>
                                            )}
                                        </div>
                                    </div>
                                </article>
                            ))}
                            <button className="button button--quiet button--small" type="button" onClick={addGroup}>
                                <Plus size={14} />
                                新增客服组
                            </button>
                        </div>
                        <div className="assistant-group-routing">
                            <strong>{assistant.name} · 可用客服组</strong>
                            <label>
                                分类失败或置信度不足时的默认组
                                <select
                                    value={defaultGroupId}
                                    onChange={(event) => setDefaultGroupId(event.target.value)}
                                >
                                    <option value="">请选择默认组</option>
                                    {routing.groups
                                        .filter(
                                            (group) =>
                                                selectedGroupIds.includes(group.id) &&
                                                group.enabled &&
                                                group.members.length > 0,
                                        )
                                        .map((group) => (
                                            <option key={group.id} value={group.id}>
                                                {group.name}
                                            </option>
                                        ))}
                                </select>
                            </label>
                            <span className="settings-footnote">
                                先选择客服组并关联至少一名成员，才能加入此助手的路由。
                                {selectedGroupIds.every((id) => !availableIds.has(id)) &&
                                    " 当前未分配可用组，保存后此助手暂停人工接待。"}
                            </span>
                        </div>
                        {affectedRoutes.length > 0 && (
                            <section className="assistant-route-impact" aria-label="受影响的助手路由">
                                <strong>共享分组变更会影响以下助手</strong>
                                <p className="settings-footnote">
                                    停用或移除全部成员的组将从这些助手的路由中移除。默认组失效时，请选择后续接待方式。
                                </p>
                                {affectedRoutes.map((route) => {
                                    const remaining = availableGroups.filter((group) =>
                                        route.groupIds.includes(group.id),
                                    );
                                    return remaining.some((group) => group.id === route.defaultGroupId) ? (
                                        <p key={route.assistantConfigId}>
                                            助手 {route.assistantConfigId}：保留现有默认组，移除不可用组。
                                        </p>
                                    ) : (
                                        <label key={route.assistantConfigId}>
                                            助手 {route.assistantConfigId} 的替代默认组
                                            <select
                                                value={routeReplacements[route.assistantConfigId] || ""}
                                                onChange={(event) =>
                                                    setRouteReplacements((current) => ({
                                                        ...current,
                                                        [route.assistantConfigId]: event.target.value,
                                                    }))
                                                }
                                            >
                                                <option value="">请选择后续接待方式</option>
                                                {(remaining.length > 0 ? remaining : availableGroups).map((group) => (
                                                    <option key={group.id} value={group.id}>
                                                        {group.name}
                                                    </option>
                                                ))}
                                                {remaining.length === 0 && (
                                                    <option value="STOP_HANDOFF">停止此助手的人工接待</option>
                                                )}
                                            </select>
                                        </label>
                                    );
                                })}
                            </section>
                        )}
                        <div className="directory-adder">
                            <div className="directory-adder-title">
                                <span>
                                    <Plus size={15} />
                                </span>
                                <strong>添加客服成员</strong>
                            </div>
                            <div className="directory-controls">
                                <select
                                    aria-label="目标客服组"
                                    value={targetGroupId}
                                    onChange={(event) => setTargetGroupId(event.target.value)}
                                >
                                    {routing.groups.map((item) => (
                                        <option key={item.id} value={item.id} disabled={!item.enabled}>
                                            {item.name}
                                            {item.enabled ? "" : "（已停止接单）"}
                                        </option>
                                    ))}
                                </select>
                                <div className="directory-search">
                                    <Search size={14} />
                                    <input
                                        value={directorySearch}
                                        onChange={(event) => setDirectorySearch(event.target.value)}
                                        placeholder="用户中心人员组关键词"
                                    />
                                </div>
                                <button
                                    className="button button--quiet button--small"
                                    type="button"
                                    onClick={() => void loadDirectoryGroups()}
                                    disabled={saving}
                                >
                                    读取人员组
                                </button>
                            </div>
                            {directoryGroups.length > 0 && (
                                <div className="directory-controls">
                                    <select
                                        aria-label="用户中心人员组"
                                        value={directoryGroupId}
                                        onChange={(event) => setDirectoryGroupId(event.target.value)}
                                    >
                                        {directoryGroups.map((item) => (
                                            <option value={item.id} key={item.id}>
                                                {item.name}
                                            </option>
                                        ))}
                                    </select>
                                    <button
                                        className="button button--quiet button--small"
                                        type="button"
                                        onClick={() => void loadAccounts()}
                                        disabled={saving}
                                    >
                                        <RefreshCw size={14} />
                                        读取账号
                                    </button>
                                    {directoryAccounts.length > 0 && (
                                        <>
                                            <select
                                                aria-label="候选客服账号"
                                                value={selectedAccount}
                                                onChange={(event) => setSelectedAccount(event.target.value)}
                                            >
                                                {directoryAccounts.map((item) => (
                                                    <option value={item.accountId} key={item.accountId}>
                                                        {item.displayName} · {item.accountId}
                                                    </option>
                                                ))}
                                            </select>
                                            <button
                                                className="button button--primary button--small"
                                                type="button"
                                                onClick={addMember}
                                            >
                                                <Plus size={14} />
                                                添加
                                            </button>
                                        </>
                                    )}
                                </div>
                            )}
                            <span className="settings-footnote">成员身份会在保存时由用户中心重新核验。</span>
                        </div>
                        <div className="settings-form-footer">
                            <span>保存使用版本比较；冲突后请重新加载并核对。</span>
                            <button className="button button--primary" type="submit" disabled={saving}>
                                <Save size={15} />
                                保存分组与路由
                            </button>
                        </div>
                    </form>

                    <ChatNotifications groups={notificationGroups} />

                    <section className="settings-section route-preview-section">
                        <div className="settings-section-heading">
                            <span className="settings-heading-icon settings-heading-icon--coral">
                                <CircleAlert size={17} />
                            </span>
                            <div>
                                <h2>分组识别测试</h2>
                                <span>使用当前页面规则，不创建人工申请或发送通知</span>
                            </div>
                        </div>
                        <label htmlFor="preview-context">输入一段模拟咨询</label>
                        <textarea
                            id="preview-context"
                            rows={4}
                            maxLength={16000}
                            value={previewText}
                            onChange={(event) => setPreviewText(event.target.value)}
                            placeholder="例如：发票抬头填错了，应该如何修改？"
                        />
                        <button
                            className="button button--quiet"
                            type="button"
                            disabled={saving || !previewText.trim()}
                            onClick={() => void preview()}
                        >
                            <Search size={15} />
                            测试分组分配
                        </button>
                        {previewResult && (
                            <div className="preview-result">
                                <span className="preview-result-dot" />
                                <span>{previewResult}</span>
                            </div>
                        )}
                    </section>

                    <form className="settings-section calendar-section" onSubmit={saveCalendar}>
                        <div className="settings-section-heading">
                            <span className="settings-heading-icon settings-heading-icon--amber">
                                <CalendarDays size={18} />
                            </span>
                            <div>
                                <h2>人工服务日历</h2>
                                <span>只影响新开始的等待周期</span>
                            </div>
                        </div>
                        <div className="calendar-fields">
                            <label>
                                业务版本
                                <input
                                    value={calendar.calendarVersion}
                                    maxLength={64}
                                    onChange={(event) =>
                                        setCalendar({ ...calendar, calendarVersion: event.target.value })
                                    }
                                />
                            </label>
                            <label>
                                时区
                                <select
                                    value={calendar.zone}
                                    onChange={(event) => setCalendar({ ...calendar, zone: event.target.value })}
                                >
                                    <option value="Asia/Shanghai">中国标准时间 · Asia/Shanghai</option>
                                    <option value="UTC">协调世界时 · UTC</option>
                                </select>
                            </label>
                        </div>
                        <div className="weekday-summary">
                            <span>
                                <Clock3 size={14} />
                                默认营业日
                            </span>
                            <div className="weekday-picker" role="group" aria-label="每周营业日">
                                {["一", "二", "三", "四", "五", "六", "日"].map((day, index) => {
                                    const value = index + 1;
                                    const selected = calendar.workingDays.includes(value);
                                    return (
                                        <button
                                            key={day}
                                            className={selected ? "weekday-on" : ""}
                                            type="button"
                                            aria-pressed={selected}
                                            onClick={() => toggleWorkingDay(value)}
                                        >
                                            {day}
                                        </button>
                                    );
                                })}
                            </div>
                            <small>至少选择一个营业日</small>
                        </div>
                        <div className="calendar-slots">
                            <div className="calendar-overrides-head">
                                <strong>每周营业时段</strong>
                                <span>可配置 1 至 8 段，不重叠</span>
                            </div>
                            {calendar.slots.map((slot, index) => (
                                <div className="calendar-slot-row" key={`slot-${index}`}>
                                    <strong>时段 {index + 1}</strong>
                                    <label>
                                        开始
                                        <input
                                            type="time"
                                            aria-label={`时段 ${index + 1} 开始`}
                                            value={slot.opens.slice(0, 5)}
                                            onChange={(event) => updateSlot(index, { opens: event.target.value })}
                                        />
                                    </label>
                                    <label>
                                        结束
                                        <input
                                            type="time"
                                            aria-label={`时段 ${index + 1} 结束`}
                                            value={slot.closes.slice(0, 5)}
                                            onChange={(event) => updateSlot(index, { closes: event.target.value })}
                                        />
                                    </label>
                                    <button
                                        type="button"
                                        className="icon-button"
                                        aria-label={`移除时段 ${index + 1}`}
                                        disabled={calendar.slots.length <= 1}
                                        onClick={() =>
                                            setCalendar({
                                                ...calendar,
                                                slots: calendar.slots.filter((_, slotIndex) => slotIndex !== index),
                                            })
                                        }
                                    >
                                        <Trash2 size={14} />
                                    </button>
                                </div>
                            ))}
                            <button
                                className="button button--quiet button--small"
                                type="button"
                                disabled={calendar.slots.length >= 8}
                                onClick={addSlot}
                            >
                                <Plus size={14} />
                                添加时段
                            </button>
                        </div>
                        <div className="calendar-overrides">
                            <div className="calendar-overrides-head">
                                <strong>日期例外</strong>
                                <span>最多 1000 个 ISO 日期覆盖</span>
                            </div>
                            <div className="calendar-controls">
                                <input
                                    type="date"
                                    value={overrideDate}
                                    onChange={(event) => setOverrideDate(event.target.value)}
                                />
                                <label className="toggle-field">
                                    <input
                                        type="checkbox"
                                        checked={overrideOpen}
                                        onChange={(event) => setOverrideOpen(event.target.checked)}
                                    />
                                    <span>{overrideOpen ? "额外营业" : "休息日"}</span>
                                </label>
                                <button
                                    className="button button--quiet button--small"
                                    type="button"
                                    disabled={!overrideDate}
                                    onClick={addOverride}
                                >
                                    <Plus size={14} />
                                    添加例外
                                </button>
                            </div>
                            {Object.entries(calendar.overrides)
                                .sort(([left], [right]) => left.localeCompare(right))
                                .map(([date, isOpen]) => (
                                    <div className="override-row" key={date}>
                                        <span>{date}</span>
                                        <strong className={isOpen ? "override-open" : "override-closed"}>
                                            {isOpen ? "额外营业" : "休息日"}
                                        </strong>
                                        <button
                                            type="button"
                                            className="icon-button"
                                            aria-label={`移除 ${date}`}
                                            onClick={() => {
                                                const overrides = { ...calendar.overrides };
                                                delete overrides[date];
                                                setCalendar({ ...calendar, overrides });
                                            }}
                                        >
                                            <Trash2 size={14} />
                                        </button>
                                    </div>
                                ))}
                        </div>
                        <div className="settings-form-footer">
                            <span>修改营业规则时请同步升级业务版本。</span>
                            <button className="button button--primary" type="submit" disabled={saving}>
                                <Save size={15} />
                                保存营业日历
                            </button>
                        </div>
                    </form>
                </div>
            )}
        </main>
    );
}
