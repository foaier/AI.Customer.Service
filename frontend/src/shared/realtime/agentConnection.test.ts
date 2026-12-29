import { beforeEach, describe, expect, it, vi } from "vitest";
import { subscribeAgentRealtime } from "./agentConnection";

const hub = vi.hoisted(() => ({
    state: "Disconnected",
    start: vi.fn(),
    stop: vi.fn(),
}));

vi.mock("@/shared/auth/client", () => ({ getAccessToken: vi.fn() }));
vi.mock("@/shared/api/client", () => ({ hubUrl: (path: string) => path }));
vi.mock("@microsoft/signalr", () => ({
    HubConnectionState: { Connected: "Connected", Disconnected: "Disconnected" },
    LogLevel: { Warning: 1 },
    HubConnectionBuilder: class {
        withUrl() {
            return this;
        }
        withAutomaticReconnect() {
            return this;
        }
        configureLogging() {
            return this;
        }
        build() {
            return {
                get state() {
                    return hub.state;
                },
                start: hub.start,
                stop: hub.stop,
                on: vi.fn(),
                onclose: vi.fn(),
                onreconnecting: vi.fn(),
                onreconnected: vi.fn(),
            };
        }
    },
}));

beforeEach(() => {
    vi.clearAllMocks();
    hub.state = "Disconnected";
    hub.start.mockImplementation(async () => {
        hub.state = "Connected";
    });
    hub.stop.mockImplementation(async () => {
        hub.state = "Disconnected";
    });
});

describe("共享客服实时连接", () => {
    it("新订阅复用已连接的 Hub，不重复启动，最后一个订阅退出时才停止", async () => {
        const firstConnected = vi.fn();
        const secondConnected = vi.fn();
        const first = subscribeAgentRealtime("shared", { onInboxChanged: vi.fn(), onConnected: firstConnected });
        await vi.waitFor(() => expect(firstConnected).toHaveBeenCalledOnce());
        const second = subscribeAgentRealtime("shared", { onInboxChanged: vi.fn(), onConnected: secondConnected });
        try {
            expect(hub.start).toHaveBeenCalledOnce();
            expect(secondConnected).toHaveBeenCalledOnce();
            first();
            expect(hub.stop).not.toHaveBeenCalled();
        } finally {
            second();
        }
        expect(hub.stop).toHaveBeenCalledOnce();
    });

    it("最后一个订阅退出时取消正在进行的自动重连", async () => {
        const connected = vi.fn();
        const dispose = subscribeAgentRealtime("reconnecting", { onInboxChanged: vi.fn(), onConnected: connected });
        await vi.waitFor(() => expect(connected).toHaveBeenCalledOnce());
        hub.state = "Reconnecting";
        dispose();
        expect(hub.stop).toHaveBeenCalledOnce();
    });
});
