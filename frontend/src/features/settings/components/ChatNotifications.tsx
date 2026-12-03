import { useEffect, useState } from "react";
import type { FormEvent } from "react";
import { BellRing, RefreshCw, Save } from "lucide-react";
import { ApiError, put, request } from "@/shared/api/client";

type ChatConfiguration = {
    version: number;
    enabled: boolean;
    deploymentEnabled: boolean;
    publicBaseUrl: string;
    chatGroup: Record<string, string>;
};
const groups = [
    { key: "SALES", legacy: "EXHIBITOR", label: "展商客服" },
    { key: "VISITOR", legacy: "VISITOR", label: "观众客服" },
    { key: "FINANCE", legacy: "MEDIA", label: "财务客服" },
    { key: "EMP", legacy: "OTHER", label: "其他客服" },
];
function readGroups(value: ChatConfiguration) {
    return Object.fromEntries(
        groups.map(({ key, legacy }) => [key, value.chatGroup[key] || value.chatGroup[legacy] || ""]),
    );
}

export default function ChatNotifications() {
    const path = `/customer-service/configuration/chat-notifications`;
    const [saved, setSaved] = useState<ChatConfiguration | null>(null);
    const [draft, setDraft] = useState<Record<string, string>>({});
    const [enabled, setEnabled] = useState(false);
    const [publicBaseUrl, setPublicBaseUrl] = useState("");
    function accept(value: ChatConfiguration) {
        setSaved(value);
        setDraft(readGroups(value));
        setEnabled(value.enabled);
        setPublicBaseUrl(value.publicBaseUrl || "");
    }
    const [revision, setRevision] = useState(0);
    const [loading, setLoading] = useState(true);
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState("");
    const [notice, setNotice] = useState("");
    useEffect(() => {
        const controller = new AbortController();
        setLoading(true);
        setSaved(null);
        setNotice("");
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
                        ? "群通知配置接口尚未启用，暂时不能保存。"
                        : reason instanceof Error
                          ? reason.message
                          : "群通知配置读取失败",
                );
            })
            .finally(() => {
                if (!controller.signal.aborted) setLoading(false);
            });
        return () => controller.abort();
    }, [path, revision]);
    const changed =
        saved &&
        (groups.some(({ key }) => (draft[key] || "").trim() !== readGroups(saved)[key]) ||
            enabled !== saved.enabled ||
            publicBaseUrl.trim() !== (saved.publicBaseUrl || ""));
    const save = async (event: FormEvent) => {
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
                chatGroup: Object.fromEntries(groups.map(({ key }) => [key, (draft[key] || "").trim()])),
            });
            accept(value);
            setNotice("群通知配置已保存。");
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "群通知保存失败");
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
                    <h2>企业微信群通知</h2>
                    <span>新转人工申请即时通知对应群，可共用同一个群</span>
                </div>
            </div>
            <fieldset disabled={loading || saving || !saved} className="chat-notification-options">
                <label className="chat-notification-field">
                    <span>启用消息推送</span>
                    <input type="checkbox" checked={enabled} onChange={(event) => setEnabled(event.target.checked)} />
                </label>
                <p className="settings-footnote">
                    默认关闭。关闭后不生成新的企微通知，已有群通知和邮件任务暂停，重新启用后继续。
                </p>
                {saved && !saved.deploymentEnabled && (
                    <p className="settings-footnote" role="status">
                        服务器尚未启用消息推送。可以保存配置，启用后才会发送。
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
            <p className="settings-footnote">填写企业微信群机器人 Webhook 中 key= 后的 Hook ID，无需填写完整地址。</p>
            {groups.map(({ key, label }) => (
                <label className="chat-notification-field" key={key}>
                    <span>{label}</span>
                    <input
                        value={draft[key] || ""}
                        onChange={(event) => setDraft((value) => ({ ...value, [key]: event.target.value }))}
                        disabled={loading || saving || !saved}
                        required={enabled}
                        pattern={"[A-Za-z0-9_\\-]{10,200}"}
                        maxLength={200}
                        autoComplete="off"
                        placeholder="群机器人 Hook ID"
                    />
                </label>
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
                    <RefreshCw size={15} />
                    重新读取
                </button>
                <button type="submit" className="button button--primary" disabled={loading || saving || !changed}>
                    <Save size={15} />
                    保存群通知
                </button>
            </div>
        </form>
    );
}
