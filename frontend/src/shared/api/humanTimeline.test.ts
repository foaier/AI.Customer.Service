import { beforeEach, describe, expect, it, vi } from "vitest";
import { request } from "./client";
import { readHumanTimeline } from "./humanTimeline";
import type { HumanMessage } from "@/shared/types/customer-service";

vi.mock("./client", () => ({ request: vi.fn() }));
beforeEach(() => vi.resetAllMocks());

function messages(start: number, count: number): HumanMessage[] {
    return Array.from({ length: count }, (_, index) => ({
        seq: start + index,
        messageId: `message-${start + index}`,
        senderRole: "AGENT",
        senderId: "agent",
        content: "人工回复",
        createdAt: "2026-12-09T10:00:00+08:00",
    }));
}

describe("人工消息恢复", () => {
    it("补读超过两页的积压直到末页，无需等待新的实时事件", async () => {
        vi.mocked(request)
            .mockResolvedValueOnce({ messages: messages(11, 100) })
            .mockResolvedValueOnce({ messages: messages(111, 100) })
            .mockResolvedValueOnce({ messages: messages(211, 5) });
        const result = await readHumanTimeline("/messages", 10);
        expect(result).toHaveLength(205);
        expect(result.at(-1)?.seq).toBe(215);
        expect(vi.mocked(request).mock.calls.map(([path]) => path)).toEqual([
            "/messages?afterSeq=10&limit=100",
            "/messages?afterSeq=110&limit=100",
            "/messages?afterSeq=210&limit=100",
        ]);
    });

    it("同会话的第二次补读等待第一次完成", async () => {
        let complete!: (value: { messages: HumanMessage[] }) => void;
        vi.mocked(request)
            .mockReturnValueOnce(
                new Promise((resolve) => {
                    complete = resolve;
                }),
            )
            .mockResolvedValueOnce({ messages: [] });
        const first = readHumanTimeline("/serial");
        await vi.waitFor(() => expect(request).toHaveBeenCalledTimes(1));
        const second = readHumanTimeline("/serial", 1);
        complete({ messages: messages(1, 1) });
        await Promise.all([first, second]);
        expect(request).toHaveBeenCalledTimes(2);
    });

    it("合并积压事件的补读并使用最小水位，已开始的查询后仍有一轮新查询", async () => {
        let complete!: (value: { messages: HumanMessage[] }) => void;
        vi.mocked(request)
            .mockReturnValueOnce(
                new Promise((resolve) => {
                    complete = resolve;
                }),
            )
            .mockResolvedValueOnce({ messages: messages(2, 3) });
        const first = readHumanTimeline("/coalesced", 0);
        await vi.waitFor(() => expect(request).toHaveBeenCalledTimes(1));
        const later = readHumanTimeline("/coalesced", 3);
        const earlier = readHumanTimeline("/coalesced", 1);
        const repeated = readHumanTimeline("/coalesced", 2);
        expect(later).toBe(earlier);
        expect(repeated).toBe(earlier);
        complete({ messages: messages(1, 1) });
        await first;
        expect(await earlier).toHaveLength(3);
        expect(vi.mocked(request).mock.calls.map(([path]) => path)).toEqual([
            "/coalesced?afterSeq=0&limit=100",
            "/coalesced?afterSeq=1&limit=100",
        ]);
    });
});
