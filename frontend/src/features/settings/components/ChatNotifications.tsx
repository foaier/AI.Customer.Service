import { useEffect, useState } from "react";
import { BellRing, RefreshCw, Save, Send } from "lucide-react";
import { ApiError, post, put, request } from "@/shared/api/client";
import type { Group } from "@/shared/types/customer-service";

type ConfigGroup = {
    id: string;
    name: string;
    enabled: boolean;
    hookConfigured: boolean;
    maskedHook: string | null;
    hookVersion: number;
};
type Delivery = {
    eventKey: string;
    groupId: string;
    groupName: string;
    state: string;
    attempts: number;
    lastError: string | null;
    createdAt: string;
    manualRetryCount: number;
};
type ChatConfiguration = {
    version: number;
    enabled: boolean;
    deploymentEnabled: boolean;
    publicBaseUrl: string;
    groups: ConfigGroup[];
};

export default function ChatNotifications({ groups }: { groups: Pick<Group, "id" | "name" | "enabled">[] }) {
    const path = `/customer-service/configuration/chat-notifications`;
    const [saved, setSaved] = useState<ChatConfiguration | null>(null);
    const [draft, setDraft] = useState<Record<string, string>>({});
    const [clearGroupIds, setClearGroupIds] = useState<string[]>([]);
    const [enabled, setEnabled] = useState(false);
    const [publicBaseUrl, setPublicBaseUrl] = useState("");
    const [deliveries, setDeliveries] = useState<Record<string, Delivery[]>>({});
    const [deliveryGroup, setDeliveryGroup] = useState("");
    const [revision, setRevision] = useState(0);
    const [loading, setLoading] = useState(true);
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState("");
    const [notice, setNotice] = useState("");

    function accept(value: ChatConfiguration) {
        setSaved(value);
        setDraft(Object.fromEntries(value.groups.map((group) => [group.id, ""])));
        setClearGroupIds([]);
        setEnabled(value.enabled);
        setPublicBaseUrl(value.publicBaseUrl || "");
    }

    useEffect(() => {
        const controller = new AbortController();
        setLoading(true);
        setSaved(null);
        request<ChatConfiguration>(path, { signal: controller.signal })
            .then((value) => {
                if (controller.signal.aborted) return;
                accept(value);
                setError("");
            })
            .catch((reason) => {
                if (controller.signal.aborted) return;
                setError(
                    reason instanceof ApiError && reason.status === 404
                        ? "分组通知配置接口尚未启用，暂时不能保存。"
                        : reason instanceof Error
                          ? reason.message
                          : "分组通知配置读取失败",
                );
            })
            .finally(() => {
                if (!controller.signal.aborted) setLoading(false);
            });
        return () => controller.abort();
    }, [path, revision]);

    const configuredGroups: ConfigGroup[] = groups.map((group) => ({
        hookConfigured: false,
        maskedHook: null,
        hookVersion: 0,
        ...saved?.groups.find((item) => item.id === group.id),
        ...group,
    }));
    const groupHooks = Object.fromEntries(
        groups.filter((group) => draft[group.id]?.trim()).map((group) => [group.id, draft[group.id].trim()]),
    );
    const changed =
        saved &&
        (Object.keys(groupHooks).length > 0 ||
            clearGroupIds.length > 0 ||
            enabled !== saved.enabled ||
            publicBaseUrl.trim() !== (saved.publicBaseUrl || ""));

    const save = async (event: React.FormEvent) => {
        event.preventDefault();
        if (!saved || !changed || saving) return;
        setSaving(true);
        setError("");
        setNotice("");
        try {
            const value = await put<ChatConfiguration>(path, {
                version: saved.version,
                enabled,
                publicBaseUrl: publicBaseUrl.trim(),
                groupHooks,
                clearGroupIds,
            });
            accept(value);
            setNotice("客服组通知配置已保存。");
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "群通知保存失败");
        } finally {
            setSaving(false);
        }
    };

    const loadDeliveries = async (groupId: string) => {
        setDeliveryGroup(groupId);
        setError("");
        try {
            const result = await request<{ deliveries: Delivery[] }>(
                `${path}/deliveries?groupId=${encodeURIComponent(groupId)}`,
            );
            setDeliveries((current) => ({ ...current, [groupId]: result.deliveries }));
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "通知投递记录读取失败");
        }
    };

    const testGroup = async (group: ConfigGroup) => {
        setSaving(true);
        setError("");
        setNotice("");
        try {
            await post(`${path}/${encodeURIComponent(group.id)}/test`, {});
            setNotice(`已向“${group.name}”发送测试通知。`);
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "测试通知发送失败");
        } finally {
            setSaving(false);
        }
    };

    const retry = async (delivery: Delivery) => {
        setSaving(true);
        setError("");
        try {
            await post(`${path}/retry`, { groupId: delivery.groupId, eventKey: delivery.eventKey });
            await loadDeliveries(delivery.groupId);
            setNotice("通知已加入重试队列。");
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "通知重试失败");
        } finally {
            setSaving(false);
        }
    };

    return (
        <form className="settings-section chat-notification-section" onSubmit={save}>
            <div className="settings-section-heading">
                <span className="settings-heading-icon settings-heading-icon--teal">
                    <BellRing size={18} />
                </span>
                <div>
                    <h2>客服组通知</h2>
                    <span>申请分配到哪个组，就推送到该组配置的企业微信群</span>
                </div>
            </div>
            <fieldset disabled={loading || saving || !saved} className="chat-notification-options">
                <label className="chat-notification-field">
                    <span>启用消息推送</span>
                    <input type="checkbox" checked={enabled} onChange={(event) => setEnabled(event.target.checked)} />
                </label>
                <p className="settings-footnote">关闭后暂停新通知和待发通知；重新启用后继续投递。</p>
                {saved && !saved.deploymentEnabled && (
                    <p className="settings-footnote" role="status">
                        服务器尚未启用外发推送，当前只能保存配置。
                    </p>
                )}
                <label className="chat-notification-field">
                    <span>客服站点地址</span>
                    <input
                        type="url"
                        value={publicBaseUrl}
                        onChange={(event) => setPublicBaseUrl(event.target.value)}
                        required={enabled}
                        maxLength={256}
                        placeholder="https://support.example.com"
                    />
                </label>
            </fieldset>
            <p className="settings-footnote">
                每个客服组可以单独配置 Hook ID。留空保留现有接收人，点“移除”才会清除凭据。
            </p>
            {saved &&
                configuredGroups.map((group) => (
                    <section className="chat-group-notification" key={group.id}>
                        <div className="chat-group-notification__heading">
                            <div>
                                <strong>{group.name}</strong>
                                <small>{group.enabled ? "接单中" : "已停止接单"}</small>
                            </div>
                            <div className="chat-group-notification__actions">
                                <button
                                    type="button"
                                    className="button button--quiet button--small"
                                    disabled={loading || saving || !group.enabled || !group.hookConfigured}
                                    onClick={() => void testGroup(group)}
                                >
                                    <Send size={14} /> 测试推送
                                </button>
                                <button
                                    type="button"
                                    className="button button--quiet button--small"
                                    disabled={loading || saving}
                                    onClick={() => void loadDeliveries(group.id)}
                                >
                                    通知记录
                                </button>
                            </div>
                        </div>
                        <label className="chat-notification-field">
                            <span>群机器人 Hook ID</span>
                            <input
                                value={draft[group.id] || ""}
                                onChange={(event) => {
                                    const value = event.target.value;
                                    setDraft((current) => ({ ...current, [group.id]: value }));
                                    setClearGroupIds((current) => current.filter((id) => id !== group.id));
                                }}
                                disabled={loading || saving}
                                pattern={"[A-Za-z0-9_\\-]{10,200}"}
                                maxLength={200}
                                autoComplete="new-password"
                                placeholder={
                                    group.hookConfigured ? `已配置 ${group.maskedHook}；输入新值可替换` : "尚未配置"
                                }
                            />
                        </label>
                        {group.hookConfigured && (
                            <button
                                type="button"
                                className="button button--quiet button--small"
                                disabled={loading || saving}
                                onClick={() => {
                                    setDraft((current) => ({ ...current, [group.id]: "" }));
                                    setClearGroupIds((current) =>
                                        current.includes(group.id)
                                            ? current.filter((id) => id !== group.id)
                                            : [...current, group.id],
                                    );
                                }}
                            >
                                {clearGroupIds.includes(group.id) ? "撤销移除通知接收人" : "移除此组的通知接收人"}
                            </button>
                        )}
                        {clearGroupIds.includes(group.id) && (
                            <p className="settings-footnote">保存后将移除此组的通知接收人。</p>
                        )}
                        {deliveryGroup === group.id && deliveries[group.id] && (
                            <div className="chat-delivery-list">
                                {deliveries[group.id].length === 0 ? (
                                    <span className="settings-footnote">暂无通知记录。</span>
                                ) : (
                                    deliveries[group.id].map((delivery) => (
                                        <div className="chat-delivery-row" key={delivery.eventKey}>
                                            <span>
                                                {new Date(delivery.createdAt).toLocaleString()} · {delivery.state}
                                                {delivery.lastError ? ` · ${delivery.lastError}` : ""}
                                            </span>
                                            {delivery.state === "DEAD" && (
                                                <button
                                                    type="button"
                                                    className="button button--quiet button--small"
                                                    disabled={saving}
                                                    onClick={() => void retry(delivery)}
                                                >
                                                    重试
                                                </button>
                                            )}
                                        </div>
                                    ))
                                )}
                            </div>
                        )}
                    </section>
                ))}
            {error && (
                <p className="inline-error" role="alert">
                    {error}
                </p>
            )}
            {notice && (
                <p className="page-success" role="status">
                    {notice}
                </p>
            )}
            <div className="settings-form-footer">
                <button
                    type="button"
                    className="button button--quiet"
                    disabled={loading || saving}
                    onClick={() => {
                        setLoading(true);
                        setRevision((value) => value + 1);
                    }}
                >
                    <RefreshCw size={15} /> 重新读取
                </button>
                <button type="submit" className="button button--primary" disabled={loading || saving || !changed}>
                    <Save size={15} /> 保存通知配置
                </button>
            </div>
        </form>
    );
}
