import { useCallback, useEffect, useRef, useState } from "react";
import type { FormEvent } from "react";
import {
    ArrowLeft,
    Search,
    X,
    ArrowDownLeft,
    ArrowUpRight,
    BellRing,
    Check,
    CheckCheck,
    Clock3,
    LoaderCircle,
    Mail,
    MessageSquareText,
    Power,
    RefreshCw,
    Send,
    ShieldCheck,
    PanelRight,
    UserRound,
    UsersRound,
} from "lucide-react";
import { ApiError, post, request } from "@/shared/api/client";
import { readHumanTimeline } from "@/shared/api/humanTimeline";
import { subscribeAgentRealtime } from "@/shared/realtime/agentConnection";
import type { Assistant, Episode, HumanMessage, InboxSummary } from "@/shared/types/customer-service";
import { useEpisodePreviews } from "@/features/agent-inbox/useEpisodePreviews";
import { useFocusScope } from "@/shared/lib/useFocusScope";
import { Link } from "react-router-dom";

type AgentMessage = {
    id: string;
    seq?: number;
    senderRole: "VISITOR" | "AGENT" | "AI";
    content: string;
    createdAt?: string;
};
type Availability = {
    status: "ONLINE" | "AWAY" | "OFFLINE";
    version: number;
    expiresAt?: string | null;
    activeConversations?: number;
    capacity?: number;
};
const activeStatuses = ["CLAIMED", "ACTIVE"];

function advanceGeneration(generation: { current: number }) {
    generation.current++;
}

export default function AgentInbox({ assistant }: { assistant: Assistant }) {
    const assistantId = assistant.assistantConfigId || assistant.configId || assistant.id;
    const query = `assistantConfigId=${encodeURIComponent(assistantId)}`;
    const [episodes, setEpisodes] = useState<Episode[]>([]);
    const [selected, setSelected] = useState<Episode | null>(null);
    const [messages, setMessages] = useState<AgentMessage[]>([]);
    const [availability, setAvailability] = useState<Availability | null>(null);
    const [inboxSummary, setInboxSummary] = useState<InboxSummary | null>(null);
    const [input, setInput] = useState("");
    const [search, setSearch] = useState("");
    const [filter, setFilter] = useState("ALL");
    const [conversationLoading, setConversationLoading] = useState(false);
    const [showDetails, setShowDetails] = useState(false);
    const detailsRef = useRef<HTMLElement>(null);
    useFocusScope(detailsRef, showDetails, () => setShowDetails(false));
    const drafts = useRef(new Map<string, string>());
    const inputRef = useRef<HTMLTextAreaElement>(null);
    const followLatest = useRef(true);
    const [busy, setBusy] = useState(false);
    const [refreshing, setRefreshing] = useState(false);
    const [error, setError] = useState("");
    const [socketState, setSocketState] = useState("CONNECTING");
    const listRef = useRef<HTMLDivElement>(null);
    const lastSeq = useRef(0);
    const textNonce = useRef(0);
    const selectedRef = useRef<Episode | null>(null);
    const selectionGeneration = useRef(0);
    const queueRefreshTimer = useRef(0);
    const queueRevision = useRef(0);
    const loadRequest = useRef(0);
    const readWatermark = useRef({ conversationId: "", seq: 0 });
    const pendingRead = useRef("");
    const openedLink = useRef("");
    const [pageVisible, setPageVisible] = useState(() => document.visibilityState === "visible");
    const previews = useEpisodePreviews(episodes);

    const syncSelection = useCallback((queue: Episode[]) => {
        const current = selectedRef.current;
        if (!current) return;
        const updated = queue.find((item) => item.episodeId === current.episodeId);
        if (updated) {
            selectedRef.current = updated;
            setSelected(updated);
            return;
        }
        selectedRef.current = null;
        selectionGeneration.current++;
        setSelected(null);
        setMessages([]);
        lastSeq.current = 0;
    }, []);

    const loadQueue = useCallback(
        async (quiet = false) => {
            const requestId = ++loadRequest.current;
            const revision = ++queueRevision.current;
            if (!quiet) setRefreshing(true);
            try {
                const [queue, currentAvailability, summary] = await Promise.all([
                    request<{ episodes: Episode[] }>(`/customer-service/agents/queue?${query}`),
                    request<Availability>(`/customer-service/agents/availability?${query}`),
                    request<InboxSummary>(`/customer-service/agents/inbox/summary?${query}`).catch(() => null),
                ]);
                if (requestId !== loadRequest.current) return;
                setAvailability(currentAvailability);
                if (revision !== queueRevision.current) return;
                setEpisodes(queue.episodes || []);
                if (summary) {
                    setInboxSummary(summary);
                }
                syncSelection(queue.episodes || []);
                setError("");
            } catch (reason) {
                if (revision !== queueRevision.current) return;
                if (reason instanceof ApiError && [401, 403].includes(reason.status)) {
                    setEpisodes([]);
                    selectedRef.current = null;
                    selectionGeneration.current++;
                    setSelected(null);
                    setMessages([]);
                    lastSeq.current = 0;
                }
                setError(reason instanceof Error ? reason.message : "队列读取失败");
            } finally {
                if (!quiet) setRefreshing(false);
            }
        },
        [query, syncSelection],
    );

    const receiveTimeline = useCallback((items: HumanMessage[]) => {
        if (!items.length) return;
        lastSeq.current = Math.max(lastSeq.current, ...items.map((item) => item.seq));
        setMessages((current) => {
            const seen = new Set(current.map((message) => message.id));
            return current.concat(
                items
                    .filter((item) => !seen.has(item.messageId))
                    .map((item) => ({
                        id: item.messageId,
                        seq: item.seq,
                        senderRole: item.senderRole,
                        content: item.content,
                        createdAt: item.createdAt,
                    })),
            );
        });
    }, []);

    const loadConversation = useCallback(
        async (episode: Episode) => {
            const generation = ++selectionGeneration.current;
            selectedRef.current = episode;
            setSelected(episode);
            setShowDetails(false);
            setInput(drafts.current.get(episode.episodeId) || "");
            followLatest.current = true;
            setConversationLoading(activeStatuses.includes(episode.status));
            setMessages([]);
            lastSeq.current = 0;
            if (!activeStatuses.includes(episode.status)) return;
            try {
                const [timeline, history] = await Promise.all([
                    readHumanTimeline(
                        `/customer-service/agents/conversations/${encodeURIComponent(episode.scope.conversationId)}/messages`,
                    ),
                    request<{ id: string; role: string; content: string }[]>(
                        `/customer-service/agents/conversations/${encodeURIComponent(episode.scope.conversationId)}/history`,
                    ),
                ]);
                if (generation !== selectionGeneration.current) return;
                setMessages(
                    (history || []).map((item, index) => ({
                        id: item.id || `ai-${index}`,
                        senderRole: item.role === "user" ? "VISITOR" : "AI",
                        content: item.content,
                    })),
                );
                receiveTimeline(timeline);
            } catch (reason) {
                if (generation === selectionGeneration.current)
                    setError(reason instanceof Error ? reason.message : "会话读取失败");
            } finally {
                if (generation === selectionGeneration.current) setConversationLoading(false);
            }
        },
        [receiveTimeline],
    );

    useEffect(() => {
        const params = new URLSearchParams(window.location.search);
        const conversationId = params.get("conversationId");
        if (!conversationId || params.get("assistantConfigId") !== assistantId) return;
        const linkKey = `${query}&conversationId=${conversationId}`;
        if (openedLink.current === linkKey) return;
        const episode = episodes.find((item) => item.scope.conversationId === conversationId);
        if (!episode) return;
        openedLink.current = linkKey;
        void loadConversation(episode);
    }, [episodes, assistantId, query, loadConversation]);

    useEffect(() => {
        const desktop = window.matchMedia("(min-width: 1440px)");
        const closeDetails = () => {
            if (desktop.matches) setShowDetails(false);
        };
        desktop.addEventListener("change", closeDetails);
        return () => desktop.removeEventListener("change", closeDetails);
    }, []);

    useEffect(() => {
        void loadQueue();
        return () => {
            advanceGeneration(loadRequest);
            advanceGeneration(queueRevision);
            advanceGeneration(selectionGeneration);
            window.clearTimeout(queueRefreshTimer.current);
        };
    }, [loadQueue]);

    const refreshSelectedTimeline = useCallback(async () => {
        const current = selectedRef.current;
        if (!current || !activeStatuses.includes(current.status)) return;
        const generation = selectionGeneration.current;
        const timeline = await readHumanTimeline(
            `/customer-service/agents/conversations/${encodeURIComponent(current.scope.conversationId)}/messages`,
            lastSeq.current,
        );
        if (generation === selectionGeneration.current && selectedRef.current?.episodeId === current.episodeId)
            receiveTimeline(timeline);
    }, [receiveTimeline]);

    const refreshRealtimeData = useCallback(() => {
        if (queueRefreshTimer.current) return;
        queueRefreshTimer.current = window.setTimeout(() => {
            queueRefreshTimer.current = 0;
            void loadQueue(true);
            void refreshSelectedTimeline().catch(() => undefined);
        }, 300);
    }, [loadQueue, refreshSelectedTimeline]);

    useEffect(() => {
        if (!assistantId) return;
        const unsubscribe = subscribeAgentRealtime(assistantId, {
            onInboxChanged: refreshRealtimeData,
            onConnected: refreshRealtimeData,
            onStatusChange: setSocketState,
            onAccessRevoked: () => {
                loadRequest.current++;
                queueRevision.current++;
                selectionGeneration.current++;
                setEpisodes([]);
                selectedRef.current = null;
                setSelected(null);
                setMessages([]);
                lastSeq.current = 0;
                setSocketState("RECONNECTING");
            },
        });
        return () => {
            window.clearTimeout(queueRefreshTimer.current);
            queueRefreshTimer.current = 0;
            unsubscribe();
        };
    }, [assistantId, refreshRealtimeData]);

    useEffect(() => {
        if (followLatest.current) listRef.current?.scrollTo({ top: listRef.current.scrollHeight, behavior: "instant" });
    }, [messages]);

    useEffect(() => {
        const updateVisibility = () => setPageVisible(document.visibilityState === "visible");
        document.addEventListener("visibilitychange", updateVisibility);
        return () => document.removeEventListener("visibilitychange", updateVisibility);
    }, []);

    useEffect(() => {
        if (!pageVisible || !selected || !activeStatuses.includes(selected.status)) return;
        const seq = messages.reduce(
            (latest, message) => (message.senderRole === "VISITOR" ? Math.max(latest, message.seq || 0) : latest),
            0,
        );
        const conversationId = selected.scope.conversationId;
        if (seq <= 0) return;
        if (readWatermark.current.conversationId !== conversationId) {
            readWatermark.current = { conversationId, seq: 0 };
        }
        if (seq <= readWatermark.current.seq || pendingRead.current === `${conversationId}:${seq}`) return;
        const requestKey = `${conversationId}:${seq}`;
        const generation = selectionGeneration.current;
        pendingRead.current = requestKey;
        post(`/customer-service/agents/conversations/${encodeURIComponent(conversationId)}/receipts`, {
            kind: "READ",
            seq,
        })
            .then(() => {
                if (generation !== selectionGeneration.current) return;
                readWatermark.current = { conversationId, seq: Math.max(seq, readWatermark.current.seq) };
                void loadQueue(true);
            })
            .catch(() => undefined)
            .finally(() => {
                if (pendingRead.current === requestKey) pendingRead.current = "";
            });
    }, [loadQueue, messages, pageVisible, selected]);

    useEffect(() => {
        if (availability?.status !== "ONLINE") return;
        const timer = window.setInterval(() => {
            post<Availability>(`/customer-service/agents/availability/heartbeat?${query}`, {
                version: availability.version,
            })
                .then(setAvailability)
                .catch(() => setAvailability((current) => (current ? { ...current, status: "OFFLINE" } : current)));
        }, 15000);
        return () => window.clearInterval(timer);
    }, [availability?.status, availability?.version, query]);

    const setStatus = async (status: Availability["status"]) => {
        setBusy(true);
        try {
            const result = await post<Availability>(`/customer-service/agents/availability?${query}`, { status });
            setAvailability(result);
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "在线状态更新失败");
        } finally {
            setBusy(false);
        }
    };

    const claim = async () => {
        if (!selected) return;
        setBusy(true);
        setError("");
        try {
            await post(
                `/customer-service/agents/conversations/${encodeURIComponent(selected.scope.conversationId)}/claim`,
                {
                    requestId: `claim_${crypto.randomUUID().replaceAll("-", "")}`,
                    expectedVersion: selected.version,
                },
            );
            await loadQueue(true);
            const current = { ...selected, status: "CLAIMED" as const, version: selected.version + 1 };
            await loadConversation(current);
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "接单未完成");
            await loadQueue(true);
        } finally {
            setBusy(false);
        }
    };

    const sendMessage = async (event: FormEvent) => {
        event.preventDefault();
        const content = input.trim();
        if (!selected || !content || busy) return;
        const target = selected;
        const generation = selectionGeneration.current;
        drafts.current.delete(target.episodeId);
        followLatest.current = true;
        setInput("");
        setBusy(true);
        setError("");
        const id = `agent_${crypto.randomUUID().replaceAll("-", "")}`;
        const optimistic = `optimistic-${++textNonce.current}`;
        setMessages((current) => [...current, { id: optimistic, senderRole: "AGENT", content }]);
        try {
            const saved = await post<HumanMessage>(
                `/customer-service/agents/conversations/${encodeURIComponent(selected.scope.conversationId)}/messages`,
                { clientMsgId: id, content },
            );
            if (generation !== selectionGeneration.current) return;
            setMessages((current) =>
                current.flatMap((message) => {
                    if (message.id !== optimistic) return [message];
                    return current.some((item) => item.id === saved.messageId)
                        ? []
                        : [{ ...message, id: saved.messageId, createdAt: saved.createdAt }];
                }),
            );
            const current = selectedRef.current;
            if (current?.status === "CLAIMED") {
                const updated = { ...current, status: "ACTIVE" as const, version: current.version + 1 };
                selectedRef.current = updated;
                setSelected(updated);
            }
            void loadQueue(true);
        } catch (reason) {
            drafts.current.set(target.episodeId, content);
            if (generation === selectionGeneration.current) {
                setMessages((current) => current.filter((message) => message.id !== optimistic));
                setInput(content);
                setError(reason instanceof Error ? reason.message : "消息发送失败");
            }
        } finally {
            setBusy(false);
            if (generation === selectionGeneration.current) inputRef.current?.focus();
        }
    };

    const resolve = async () => {
        if (!selected || !window.confirm("结束本次人工接待？访客随后可以继续咨询 AI。")) return;
        setBusy(true);
        try {
            await post(
                `/customer-service/agents/conversations/${encodeURIComponent(selected.scope.conversationId)}/resolve`,
                {
                    requestId: `resolve_${crypto.randomUUID().replaceAll("-", "")}`,
                    expectedVersion: selected.version,
                },
            );
            const resolved = { ...selected, status: "RESOLVED" as const, version: selected.version + 1 };
            selectedRef.current = resolved;
            setSelected(resolved);
            setError("");
            await loadQueue(true);
        } catch (reason) {
            setError(reason instanceof Error ? reason.message : "结束接待失败");
        } finally {
            setBusy(false);
        }
    };

    const requested = episodes.filter((item) => item.status === "REQUESTED").length;
    const mine = episodes.filter((item) => activeStatuses.includes(item.status)).length;
    const unreadMessages =
        inboxSummary?.unreadMessageCount ?? episodes.reduce((sum, item) => sum + (item.unreadCount || 0), 0);

    const visibleEpisodes = episodes
        .filter((item) => {
            const matchesStatus =
                filter === "ALL" ||
                (filter === "REQUESTED" ? item.status === "REQUESTED" : activeStatuses.includes(item.status));
            return (
                matchesStatus &&
                [item.principalId, item.contactName, item.contactEmail, item.scope.conversationId].some((value) =>
                    value?.toLowerCase().includes(search.toLowerCase()),
                )
            );
        })
        .sort((a, b) => Number((b.unreadCount || 0) > 0) - Number((a.unreadCount || 0) > 0));
    const backToQueue = () => {
        setShowDetails(false);
        selectionGeneration.current++;
        selectedRef.current = null;
        setSelected(null);
        setMessages([]);
    };

    return (
        <main className={"agent-page inbox-page " + (selected ? "has-selection" : "")}>
            <div className="agent-page-header">
                <div>
                    <h1>在线接待</h1>
                    <p className="page-subtitle">集中处理访客咨询</p>
                </div>
                <div className="page-header-actions">
                    <span
                        className={"realtime-indicator " + (socketState === "CONNECTED" ? "is-connected" : "")}
                        role="status"
                    >
                        <span />
                        {socketState === "CONNECTED" ? "实时已连接" : "正在连接"}
                    </span>
                    <div className="availability-switch" role="group" aria-label="在线状态">
                        <button
                            type="button"
                            className={availability?.status === "ONLINE" ? "selected" : ""}
                            disabled={busy}
                            onClick={() => void setStatus("ONLINE")}
                        >
                            <span className="availability-dot availability-dot--online" />
                            上线
                        </button>
                        <button
                            type="button"
                            className={availability?.status === "AWAY" ? "selected" : ""}
                            disabled={busy}
                            onClick={() => void setStatus("AWAY")}
                        >
                            <span className="availability-dot availability-dot--away" />
                            暂离
                        </button>
                        <button
                            type="button"
                            className={availability?.status === "OFFLINE" ? "selected" : ""}
                            disabled={busy}
                            onClick={() => void setStatus("OFFLINE")}
                        >
                            <Power size={13} />
                            下线
                        </button>
                    </div>
                    <button
                        className="button button--quiet"
                        aria-label="刷新接待队列"
                        type="button"
                        onClick={() => void loadQueue()}
                        disabled={refreshing}
                    >
                        <RefreshCw size={16} className={refreshing ? "spin" : ""} />
                        刷新
                    </button>
                </div>
            </div>

            {error && (
                <div className="page-alert" role="alert">
                    {error}
                    <button className="icon-button" type="button" aria-label="关闭" onClick={() => setError("")}>
                        ×
                    </button>
                </div>
            )}
            <div className="agent-metrics">
                <div className="metric-item">
                    <span className="metric-icon metric-icon--amber">
                        <ArrowDownLeft size={17} />
                    </span>
                    <div>
                        <span>待接单</span>
                        <strong>{inboxSummary?.pendingReceptionCount ?? requested}</strong>
                    </div>
                </div>
                <div className="metric-item">
                    <span className="metric-icon metric-icon--teal">
                        <UsersRound size={17} />
                    </span>
                    <div>
                        <span>我的接待</span>
                        <strong>{mine}</strong>
                    </div>
                </div>
                <div className="metric-item">
                    <span className="metric-icon metric-icon--coral">
                        <BellRing size={17} />
                    </span>
                    <div>
                        <span>未读访客消息</span>
                        <strong>{unreadMessages}</strong>
                    </div>
                </div>
                <Link to="/b/followups" className="metric-item metric-item--link">
                    <span className="metric-icon metric-icon--amber">
                        <Mail size={17} />
                    </span>
                    <div>
                        <span>新留言</span>
                        <strong>{inboxSummary?.newFollowupCount ?? 0}</strong>
                    </div>
                </Link>
            </div>

            <div className={`agent-workspace ${selected ? "has-conversation" : ""}`}>
                <section className="queue-panel">
                    <div className="queue-panel-head">
                        <div>
                            <h2>接待队列</h2>
                            <span>未读会话优先</span>
                        </div>
                        <span className="queue-count">{episodes.length}</span>
                    </div>
                    <div className="queue-search">
                        <Search size={17} />
                        <input
                            aria-label="搜索接待会话"
                            placeholder="搜索访客、邮箱或会话编号"
                            value={search}
                            onChange={(event) => setSearch(event.target.value)}
                        />
                        {search && (
                            <button
                                className="icon-button"
                                type="button"
                                aria-label="清除会话搜索"
                                onClick={() => setSearch("")}
                            >
                                <X size={15} />
                            </button>
                        )}
                    </div>
                    <div className="queue-filter" role="group" aria-label="筛选接待状态">
                        {[
                            { id: "ALL", label: "全部", count: episodes.length },
                            { id: "REQUESTED", label: "待接单", count: requested },
                            { id: "MINE", label: "接待中", count: mine },
                        ].map((tab) => (
                            <button
                                key={tab.id}
                                type="button"
                                aria-pressed={filter === tab.id}
                                className={filter === tab.id ? "is-active" : ""}
                                onClick={() => setFilter(tab.id)}
                            >
                                {tab.label}
                                <span>{tab.count}</span>
                            </button>
                        ))}
                    </div>
                    <div className="queue-list">
                        {visibleEpisodes.map((item) => {
                            const isSelected = selected?.episodeId === item.episodeId;
                            const isRequested = item.status === "REQUESTED";
                            const preview =
                                isSelected && messages.length
                                    ? messages.at(-1)!.content
                                    : previews[item.episodeId] || (isRequested ? "等待接待" : "正在读取消息…");
                            return (
                                <button
                                    key={item.episodeId}
                                    type="button"
                                    className={`queue-item ${isSelected ? "active" : ""}`}
                                    aria-pressed={isSelected}
                                    onClick={() => void loadConversation(item)}
                                >
                                    <span className={`queue-avatar ${isRequested ? "queue-avatar--new" : ""}`}>
                                        <UserRound size={17} />
                                    </span>
                                    <span className="queue-item-body">
                                        <span className="queue-item-top">
                                            <strong>{item.contactName || item.principalId || "访客"}</strong>
                                            <time>{formatAge(item.requestedAt)}</time>
                                        </span>
                                        <span className="queue-preview" title={preview}>
                                            {preview}
                                        </span>
                                        <span className="queue-item-bottom">
                                            <span className={`status-label status-label--${item.status.toLowerCase()}`}>
                                                {statusName(item.status)}
                                            </span>
                                            {item.agentDisplayName && <span>客服：{item.agentDisplayName}</span>}
                                            <span className="queue-session">{item.scope.conversationId.slice(-8)}</span>
                                        </span>
                                    </span>
                                    {isRequested && <span className="new-request-dot" />}
                                    {typeof item.unreadCount === "number" && item.unreadCount > 0 && (
                                        <span className="unread-pill" aria-label={`${item.unreadCount} 条未读访客消息`}>
                                            {item.unreadCount > 99 ? "99+" : item.unreadCount}
                                        </span>
                                    )}
                                </button>
                            );
                        })}
                        {refreshing && episodes.length === 0 && (
                            <div className="queue-skeleton" role="status" aria-label="正在读取接待队列">
                                {[1, 2, 3].map((item) => (
                                    <div key={item}>
                                        <span />
                                        <span />
                                        <span />
                                    </div>
                                ))}
                            </div>
                        )}
                        {!refreshing && visibleEpisodes.length === 0 && (
                            <div className="queue-empty">
                                <span className="queue-empty-icon">
                                    <CheckCheck size={21} />
                                </span>
                                <strong>{search || filter !== "ALL" ? "没有匹配的会话" : "暂时没有待处理会话"}</strong>
                                <span>
                                    {search || filter !== "ALL"
                                        ? "试试其他关键词或切换接待状态"
                                        : "新的咨询会自动出现在这里"}
                                </span>
                            </div>
                        )}
                    </div>
                    <div className="queue-panel-foot">
                        <span>
                            <CheckCheck size={14} /> 仅打开会话后标记已读
                        </span>
                    </div>
                </section>

                <section className="conversation-panel">
                    {!selected ? (
                        <div className="conversation-empty">
                            <div className="empty-illustration">
                                <MessageSquareText size={26} />
                                <span />
                            </div>
                            <h2>选择一条接待记录</h2>
                            <p>
                                从左侧选择会话，查看消息并开始回复。
                                <br />
                                新的接待申请需要先认领。
                            </p>
                        </div>
                    ) : (
                        <>
                            <div className="conversation-header">
                                <button
                                    className="icon-button conversation-back"
                                    type="button"
                                    aria-label="返回接待队列"
                                    onClick={backToQueue}
                                >
                                    <ArrowLeft size={20} />
                                </button>
                                <div className="visitor-identity">
                                    <span className="queue-avatar queue-avatar--large">
                                        <UserRound size={18} />
                                    </span>
                                    <div>
                                        <strong>{selected.contactName || selected.principalId || "访客"}</strong>
                                        <span>在线咨询 · {selected.scope.conversationId.slice(-12)}</span>
                                        {(selected.contactName || selected.contactEmail) && (
                                            <span className="contact-profile-line">
                                                {selected.contactName && <strong>{selected.contactName}</strong>}
                                                {selected.contactEmail && (
                                                    <a href={`mailto:${selected.contactEmail}`}>
                                                        {selected.contactEmail}
                                                    </a>
                                                )}
                                            </span>
                                        )}
                                    </div>
                                </div>
                                <div className="conversation-header-actions">
                                    <span className={`status-label status-label--${selected.status.toLowerCase()}`}>
                                        {statusName(selected.status)}
                                    </span>
                                    <button
                                        className="icon-button details-toggle"
                                        type="button"
                                        aria-label="查看访客资料"
                                        aria-expanded={showDetails}
                                        aria-controls="customer-details"
                                        onClick={() => setShowDetails(true)}
                                    >
                                        <PanelRight size={18} />
                                    </button>
                                    {selected.status === "REQUESTED" && (
                                        <button
                                            className="button button--primary button--small"
                                            type="button"
                                            disabled={busy}
                                            onClick={() => void claim()}
                                        >
                                            {busy ? (
                                                <LoaderCircle className="spin" size={15} />
                                            ) : (
                                                <ArrowDownLeft size={15} />
                                            )}{" "}
                                            接单
                                        </button>
                                    )}
                                    {activeStatuses.includes(selected.status) && (
                                        <button
                                            className="button button--quiet button--small"
                                            type="button"
                                            disabled={busy}
                                            onClick={() => void resolve()}
                                        >
                                            <Check size={15} />
                                            结束接待
                                        </button>
                                    )}
                                </div>
                            </div>
                            {selected.status === "REQUESTED" ? (
                                <div className="claim-gate">
                                    <span className="claim-gate-icon">
                                        <ShieldCheck size={19} />
                                    </span>
                                    <div>
                                        <strong>这位访客正在等待接待</strong>
                                        <span>认领后即可查看对话并回复访客。</span>
                                    </div>
                                    <button
                                        className="button button--primary"
                                        type="button"
                                        onClick={() => void claim()}
                                        disabled={busy}
                                    >
                                        {busy ? "正在处理" : "认领并查看"}
                                    </button>
                                </div>
                            ) : (
                                <>
                                    <div className="conversation-context">
                                        <span>
                                            <Clock3 size={14} />
                                            申请于 {formatDate(selected.requestedAt)}
                                        </span>
                                        <span>
                                            <ShieldCheck size={14} />{" "}
                                            {selected.triggerSource === "VISITOR_DIRECT_REQUEST"
                                                ? "访客主动申请"
                                                : selected.triggerSource
                                                  ? "人工建议确认"
                                                  : "人工接待"}
                                        </span>
                                        {selected.autoCloseAt && selected.status === "ACTIVE" && (
                                            <span>
                                                <Clock3 size={14} />
                                                无新访客消息时将于 {formatDate(selected.autoCloseAt)} 自动结束
                                            </span>
                                        )}
                                    </div>
                                    <div
                                        ref={listRef}
                                        className="agent-thread"
                                        role="log"
                                        aria-live="polite"
                                        onScroll={(event) => {
                                            const el = event.currentTarget;
                                            followLatest.current =
                                                el.scrollHeight - el.scrollTop - el.clientHeight < 100;
                                        }}
                                    >
                                        {messages.map((message) => (
                                            <div
                                                key={message.id}
                                                className={`agent-message agent-message--${message.senderRole.toLowerCase()}`}
                                            >
                                                <span className="agent-message-mark">
                                                    {message.senderRole === "AI"
                                                        ? "AI"
                                                        : message.senderRole === "AGENT"
                                                          ? "我"
                                                          : "访客"}
                                                </span>
                                                <div>
                                                    <span className="agent-message-author">
                                                        {message.senderRole === "AI"
                                                            ? "AI 助手"
                                                            : message.senderRole === "AGENT"
                                                              ? "我"
                                                              : "访客"}
                                                        {message.createdAt && (
                                                            <time
                                                                dateTime={message.createdAt}
                                                                title={formatDate(message.createdAt)}
                                                            >
                                                                {new Date(message.createdAt).toLocaleTimeString(
                                                                    "zh-CN",
                                                                    { hour: "2-digit", minute: "2-digit" },
                                                                )}
                                                            </time>
                                                        )}
                                                    </span>
                                                    <p>{message.content}</p>
                                                </div>
                                            </div>
                                        ))}
                                        {messages.length === 0 && (
                                            <div className="thread-loading">
                                                {conversationLoading ? (
                                                    <>
                                                        <span className="loader" />
                                                        正在读取会话
                                                    </>
                                                ) : (
                                                    "会话已就绪，发送第一条回复吧。"
                                                )}
                                            </div>
                                        )}
                                    </div>
                                    {activeStatuses.includes(selected.status) ? (
                                        <form className="agent-composer" onSubmit={sendMessage}>
                                            <label htmlFor="agent-reply">回复访客</label>
                                            <div>
                                                <textarea
                                                    id="agent-reply"
                                                    ref={inputRef}
                                                    disabled={conversationLoading || busy}
                                                    value={input}
                                                    maxLength={4000}
                                                    rows={2}
                                                    onChange={(event) => {
                                                        setInput(event.target.value);
                                                        drafts.current.set(selected.episodeId, event.target.value);
                                                    }}
                                                    onKeyDown={(event) => {
                                                        if (
                                                            event.key === "Enter" &&
                                                            !event.shiftKey &&
                                                            !event.nativeEvent.isComposing &&
                                                            event.keyCode !== 229
                                                        ) {
                                                            event.preventDefault();
                                                            event.currentTarget.form?.requestSubmit();
                                                        }
                                                    }}
                                                    placeholder="输入回复…"
                                                />
                                            </div>
                                            <div className="agent-composer-actions">
                                                <span className="composer-hint">Enter 发送 · Shift + Enter 换行</span>
                                                <button
                                                    className="button button--primary"
                                                    type="submit"
                                                    disabled={conversationLoading || !input.trim() || busy}
                                                    aria-label="发送回复"
                                                >
                                                    {busy ? (
                                                        <LoaderCircle className="spin" size={15} />
                                                    ) : (
                                                        <Send size={15} />
                                                    )}
                                                    发送
                                                </button>
                                            </div>
                                        </form>
                                    ) : (
                                        <div className="resolved-banner">
                                            <Check size={15} /> {resolutionText(selected.resolutionReason)}
                                        </div>
                                    )}
                                </>
                            )}
                        </>
                    )}
                    <div className="conversation-footer">
                        <span>
                            <ArrowUpRight size={13} />
                            接待记录实时同步
                        </span>
                        <span>草稿自动保留</span>
                    </div>
                </section>
                {selected && (
                    <>
                        {showDetails && (
                            <button
                                className="details-backdrop"
                                type="button"
                                aria-label="关闭访客资料"
                                onClick={() => setShowDetails(false)}
                            />
                        )}
                        <aside
                            ref={detailsRef}
                            id="customer-details"
                            className={`customer-details ${showDetails ? "is-open" : ""}`}
                            role={showDetails ? "dialog" : undefined}
                            aria-modal={showDetails || undefined}
                            aria-label="访客资料"
                        >
                            <div className="customer-details-heading">
                                <h2>访客资料</h2>
                                <button
                                    className="icon-button details-close"
                                    type="button"
                                    aria-label="收起访客资料"
                                    onClick={() => setShowDetails(false)}
                                >
                                    <X size={18} />
                                </button>
                            </div>
                            <div className="customer-details-body">
                                <div className="customer-profile">
                                    <span className="customer-avatar">
                                        <UserRound size={25} strokeWidth={1.6} />
                                    </span>
                                    <strong>{selected.contactName || selected.principalId || "访客"}</strong>
                                    <span>在线咨询访客</span>
                                </div>
                                <section className="customer-detail-section">
                                    <h3>联系信息</h3>
                                    <dl>
                                        <dt>称呼</dt>
                                        <dd>{selected.contactName || "未提供"}</dd>
                                        <dt>邮箱</dt>
                                        <dd>
                                            {selected.contactEmail ? (
                                                <a href={`mailto:${selected.contactEmail}`}>{selected.contactEmail}</a>
                                            ) : (
                                                "未提供"
                                            )}
                                        </dd>
                                        <dt>访客标识</dt>
                                        <dd>{selected.principalId || "未提供"}</dd>
                                    </dl>
                                </section>
                                <section className="customer-detail-section">
                                    <h3>本次接待</h3>
                                    <dl>
                                        <dt>状态</dt>
                                        <dd>
                                            <span
                                                className={`status-label status-label--${selected.status.toLowerCase()}`}
                                            >
                                                {statusName(selected.status)}
                                            </span>
                                        </dd>
                                        <dt>接待客服</dt>
                                        <dd>{selected.agentDisplayName || selected.agentId || "未分配"}</dd>
                                        <dt>申请时间</dt>
                                        <dd>{formatDate(selected.requestedAt)}</dd>
                                        <dt>所属助手</dt>
                                        <dd>{assistant.name}</dd>
                                        {selected.groupId && (
                                            <>
                                                <dt>接待组</dt>
                                                <dd>{selected.groupId}</dd>
                                            </>
                                        )}
                                    </dl>
                                </section>
                                <details className="customer-detail-section conversation-identifiers">
                                    <summary>会话标识</summary>
                                    <p>{selected.scope.conversationId}</p>
                                </details>
                            </div>
                        </aside>
                    </>
                )}
            </div>
        </main>
    );
}

function statusName(status: string) {
    return (
        (
            {
                REQUESTED: "待接单",
                CLAIMED: "已接单",
                ACTIVE: "接待中",
                RESOLVED: "已结束",
                CANCELLED: "已取消",
            } as Record<string, string>
        )[status] || status
    );
}

function resolutionText(reason?: Episode["resolutionReason"]) {
    if (reason === "VISITOR_INACTIVE_5M") return "访客 5 分钟未回复，本次接待已自动结束";
    if (reason === "AGENT_MANUAL") return "客服已结束本次接待";
    return "本次接待已结束";
}

function formatAge(value: string) {
    const minutes = Math.max(0, Math.floor((Date.now() - new Date(value).getTime()) / 60000));
    if (minutes < 1) return "刚刚";
    if (minutes < 60) return `${minutes} 分钟`;
    return `${Math.floor(minutes / 60)} 小时`;
}

function formatDate(value: string) {
    return new Intl.DateTimeFormat("zh-CN", {
        month: "numeric",
        day: "numeric",
        hour: "2-digit",
        minute: "2-digit",
    }).format(new Date(value));
}
