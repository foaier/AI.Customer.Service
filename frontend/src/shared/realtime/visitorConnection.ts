import { HubConnectionBuilder, LogLevel } from "@microsoft/signalr";
import { post, hubUrl } from "@/shared/api/client";
import { createRealtimeEventIdGate } from "./eventIdGate";

export type VisitorRealtimeListener = {
    onConversationChanged: (eventId: string) => void;
    onConnected?: () => void;
    onAccessRevoked?: () => void;
};

type VisitorTicket = { token: string; expiresAt: string };

/**
 * 为限定会话签发短期票据并连接访客 Hub，重连时重新申请票据。
 */
export function connectVisitorRealtime(conversationId: string, listener: VisitorRealtimeListener): () => void {
    let disposed = false;
    let revoked = false;
    let retry = 0;
    let retryTimer = 0;
    let ticket: VisitorTicket | null = null;
    let issuing: Promise<VisitorTicket> | null = null;
    const acceptEventId = createRealtimeEventIdGate();
    const connection = new HubConnectionBuilder()
        .withUrl(hubUrl("/hubs/visitor"), {
            accessTokenFactory: async () => {
                if (!ticket || Date.parse(ticket.expiresAt) <= Date.now() + 5000) {
                    issuing ??= post<VisitorTicket>("/customer-service/realtime/visitor-ticket", { conversationId });
                    try {
                        ticket = await issuing;
                    } finally {
                        issuing = null;
                    }
                }
                return ticket.token;
            },
        })
        .withAutomaticReconnect([0, 2000, 5000, 10000, 15000])
        .configureLogging(LogLevel.Warning)
        .build();

    const connect = async () => {
        try {
            ticket = null;
            await connection.start();
            if (disposed || revoked) {
                await connection.stop();
                return;
            }
            retry = 0;
            if (!disposed) listener.onConnected?.();
        } catch {
            if (disposed || revoked) return;
            retryTimer = window.setTimeout(connect, Math.min(1000 * 2 ** retry++, 15000));
        }
    };

    connection.on("ConversationChanged", (eventId: unknown) => {
        if (!acceptEventId(eventId)) return;
        listener.onConversationChanged(typeof eventId === "string" ? eventId : "");
    });
    connection.on("AccessRevoked", () => {
        revoked = true;
        listener.onAccessRevoked?.();
        void connection.stop();
    });
    connection.onreconnecting(() => {
        ticket = null;
    });
    connection.onreconnected(() => {
        if (disposed || revoked) void connection.stop();
        else listener.onConnected?.();
    });
    connection.onclose(() => {
        if (!disposed && !revoked) retryTimer = window.setTimeout(connect, Math.min(1000 * 2 ** retry++, 15000));
    });
    void connect();

    return () => {
        disposed = true;
        window.clearTimeout(retryTimer);
        void connection.stop();
    };
}
