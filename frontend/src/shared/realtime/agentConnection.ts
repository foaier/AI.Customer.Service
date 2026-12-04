import { HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";
import { getAccessToken } from "@/shared/auth/client";
import { hubUrl } from "@/shared/api/client";
import { createRealtimeEventIdGate } from "./eventIdGate";

export type RealtimeConnectionState = "CONNECTING" | "CONNECTED" | "RECONNECTING";

export type AgentRealtimeListener = {
    onInboxChanged: (eventId: string) => void;
    onConnected?: () => void;
    onStatusChange?: (state: RealtimeConnectionState) => void;
    onAccessRevoked?: () => void;
};

type AgentConnectionEntry = {
    connection: ReturnType<HubConnectionBuilder["build"]>;
    listeners: Set<AgentRealtimeListener>;
    running: boolean;
    revoked: boolean;
    state: RealtimeConnectionState;
    acceptEventId: (eventId: unknown) => boolean;
};

const connections = new Map<string, AgentConnectionEntry>();

function notify(entry: AgentConnectionEntry, action: (listener: AgentRealtimeListener) => void): void {
    for (const listener of entry.listeners) {
        try {
            action(listener);
        } catch (error) {
            console.error("客服实时连接回调失败", error);
        }
    }
}

function setState(entry: AgentConnectionEntry, state: RealtimeConnectionState): void {
    entry.state = state;
    notify(entry, (listener) => listener.onStatusChange?.(state));
}

async function start(entry: AgentConnectionEntry, assistantId: string): Promise<void> {
    if (entry.running) return;
    entry.running = true;
    let retry = 0;
    try {
        while (connections.get(assistantId) === entry && entry.listeners.size > 0 && !entry.revoked) {
            try {
                setState(entry, retry === 0 ? "CONNECTING" : "RECONNECTING");
                await entry.connection.start();
                if (connections.get(assistantId) !== entry || entry.listeners.size === 0 || entry.revoked) {
                    await entry.connection.stop();
                    return;
                }
                retry = 0;
                setState(entry, "CONNECTED");
                notify(entry, (listener) => listener.onConnected?.());
                return;
            } catch {
                if (connections.get(assistantId) !== entry || entry.listeners.size === 0 || entry.revoked) return;
                setState(entry, "RECONNECTING");
                await new Promise((resolve) => window.setTimeout(resolve, Math.min(1000 * 2 ** retry++, 15000)));
            }
        }
    } finally {
        entry.running = false;
    }
}

function createEntry(assistantId: string): AgentConnectionEntry {
    const connection = new HubConnectionBuilder()
        .withUrl(`${hubUrl("/hubs/agent")}?assistantConfigId=${encodeURIComponent(assistantId)}`, {
            accessTokenFactory: getAccessToken,
        })
        .withAutomaticReconnect([0, 2000, 5000, 10000, 15000])
        .configureLogging(LogLevel.Warning)
        .build();
    const entry: AgentConnectionEntry = {
        connection,
        listeners: new Set(),
        running: false,
        revoked: false,
        state: "CONNECTING",
        acceptEventId: createRealtimeEventIdGate(),
    };
    connection.on("InboxChanged", (eventId: unknown) => {
        if (!entry.acceptEventId(eventId)) return;
        notify(entry, (listener) => listener.onInboxChanged(typeof eventId === "string" ? eventId : ""));
    });
    connection.on("AccessRevoked", () => {
        entry.revoked = true;
        notify(entry, (listener) => listener.onAccessRevoked?.());
        void connection.stop();
    });
    connection.onreconnecting(() => setState(entry, "RECONNECTING"));
    connection.onreconnected(() => {
        if (connections.get(assistantId) !== entry || entry.listeners.size === 0 || entry.revoked) {
            void connection.stop();
            return;
        }
        setState(entry, "CONNECTED");
        notify(entry, (listener) => listener.onConnected?.());
    });
    connection.onclose(() => {
        if (!entry.revoked && entry.listeners.size > 0) void start(entry, assistantId);
    });
    return entry;
}

/**
 * 为同一助手范围复用客服 Hub 连接，并在最后一个页面卸载时释放连接。
 */
export function subscribeAgentRealtime(assistantId: string, listener: AgentRealtimeListener): () => void {
    const entry = connections.get(assistantId) ?? createEntry(assistantId);
    if (!connections.has(assistantId)) connections.set(assistantId, entry);
    entry.listeners.add(listener);
    listener.onStatusChange?.(entry.state);
    void start(entry, assistantId);

    return () => {
        entry.listeners.delete(listener);
        if (entry.listeners.size !== 0) return;
        if (connections.get(assistantId) === entry) connections.delete(assistantId);
        if (entry.connection.state === HubConnectionState.Connected) void entry.connection.stop();
    };
}

/**
 * 读取共享客服连接的实时状态，供需要显示连接指示器的页面使用。
 */
export function isAgentRealtimeConnected(assistantId: string): boolean {
    return connections.get(assistantId)?.connection.state === HubConnectionState.Connected;
}
