import { beforeEach, describe, expect, it, vi } from "vitest";
import { post } from "@/shared/api/client";
import { connectVisitorRealtime } from "./visitorConnection";

const hub = vi.hoisted(() => ({
    factory: null as null | (() => Promise<string>),
    reconnecting: null as null | (() => void),
    start: vi.fn(),
    stop: vi.fn(),
}));
vi.mock("@/shared/api/client", () => ({ post: vi.fn(), hubUrl: (path: string) => path }));
vi.mock("@microsoft/signalr", () => ({
    HubConnectionState: { Connected: "Connected" },
    LogLevel: { Warning: 1 },
    HubConnectionBuilder: class {
        withUrl(_url: string, options: { accessTokenFactory: () => Promise<string> }) {
            hub.factory = options.accessTokenFactory;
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
                state: "Connected",
                start: hub.start,
                stop: hub.stop,
                on: vi.fn(),
                onclose: vi.fn(),
                onreconnected: vi.fn(),
                onreconnecting: (callback: () => void) => {
                    hub.reconnecting = callback;
                },
            };
        }
    },
}));

beforeEach(() => {
    vi.clearAllMocks();
    hub.start.mockResolvedValue(undefined);
    hub.stop.mockResolvedValue(undefined);
});
describe("访客连接票据", () => {
    it("协商与传输复用票据，下一轮重连才换取新票据", async () => {
        vi.mocked(post)
            .mockResolvedValueOnce({ token: "first-ticket", expiresAt: new Date(Date.now() + 120000).toISOString() })
            .mockResolvedValueOnce({ token: "second-ticket", expiresAt: new Date(Date.now() + 120000).toISOString() });
        const dispose = connectVisitorRealtime("conversation", { onConversationChanged: vi.fn() });
        try {
            expect(await Promise.all([hub.factory!(), hub.factory!()])).toEqual(["first-ticket", "first-ticket"]);
            expect(post).toHaveBeenCalledTimes(1);
            hub.reconnecting!();
            expect(await hub.factory!()).toBe("second-ticket");
            expect(post).toHaveBeenCalledTimes(2);
        } finally {
            dispose();
        }
    });
});
