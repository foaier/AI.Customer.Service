import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import VisitorPage from "./VisitorPage";
import { post, request, streamChat } from "@/shared/api/client";
import { connectVisitorRealtime } from "@/shared/realtime/visitorConnection";

vi.mock("@/shared/api/client", () => ({ post: vi.fn(), request: vi.fn(), streamChat: vi.fn() }));
vi.mock("@/shared/realtime/visitorConnection", () => ({ connectVisitorRealtime: vi.fn(() => () => undefined) }));

const payloadKey = "cs.handoff.payload.assistant-a.conversation-a";
const pending = {
    requestId: "handoff-offline",
    followupRequestId: "followup-offline",
    email: "visitor@example.com",
    contactName: null,
    content: "请核实退款进度",
    expectedVersion: 3,
};
const closedEpisode = {
    episodeId: "episode-a",
    scope: { conversationId: "conversation-a", assistantConfigId: "assistant-a" },
    status: "CANCELLED",
    version: 2,
};
let hasEpisode = false;
let submittedRequestId = "";

function renderVisitor() {
    return render(<VisitorPage assistant={{ id: "assistant-a", name: "客服助手" }} />);
}

describe("offline handoff recovery", () => {
    beforeEach(() => {
        vi.resetAllMocks();
        sessionStorage.clear();
        hasEpisode = false;
        submittedRequestId = "";
        HTMLElement.prototype.scrollTo = vi.fn();
        vi.mocked(request).mockImplementation(async (path) => {
            if (path.startsWith("/agent/sessionId")) return { sessionId: "conversation-a" };
            if (path.startsWith("/agent/history_detail")) return { messages: [] };
            if (path.endsWith("/handoffs/latest")) return { episode: hasEpisode ? closedEpisode : null };
            if (path.endsWith("/handoff-proposals/pending")) return { proposals: [] };
            if (path.endsWith("/followup-form")) {
                return submittedRequestId ? { requestId: submittedRequestId, content: pending.content } : { form: {} };
            }
            if (path.endsWith("/survey")) return { survey: null };
            if (path.includes("/messages?")) return { messages: [] };
            if (path.endsWith("/waiting"))
                return { version: 3, state: submittedRequestId ? "FOLLOW_UP" : "NEED_EMAIL" };
            throw new Error(`Unexpected request: ${path}`);
        });
        vi.mocked(streamChat).mockImplementation(async (_path, _body, _onText, onCard) => {
            onCard?.({
                status: "handoff.offline_followup_required",
                data: {
                    requestId: "handoff-offline",
                    nextOpensAt: "2026-11-26T01:00:00Z",
                    timeZone: "Asia/Shanghai",
                    serviceHours: {
                        workingDays: [2, 3, 4],
                        slots: [
                            { opens: "09:00", closes: "12:00" },
                            { opens: "13:00", closes: "17:00" },
                        ],
                    },
                },
            });
        });
    });

    it("keeps the form available and replays the original submission after a lost response", async () => {
        const user = userEvent.setup();
        const formBodies: unknown[] = [];
        vi.mocked(post).mockImplementation(async (path, body) => {
            hasEpisode = true;
            if (path.endsWith("/handoffs")) return closedEpisode;
            formBodies.push(body);
            if (formBodies.length === 1) throw new Error("网络连接中断");
            submittedRequestId = (body as { requestId: string }).requestId;
            return {};
        });
        renderVisitor();
        await waitFor(() => expect(screen.getByLabelText("输入你的问题")).toBeEnabled());
        await user.type(screen.getByLabelText("输入你的问题"), "请转人工");
        await user.click(screen.getByRole("button", { name: "发送消息" }));
        expect(post).not.toHaveBeenCalled();
        await user.type(await screen.findByLabelText("联系邮箱"), pending.email);
        await user.type(screen.getByLabelText("问题描述"), pending.content);
        expect(
            screen.getByText(
                (_, element) =>
                    element?.tagName === "P" &&
                    element.textContent?.includes(
                        "常规服务时间：周二至周四 09:00–12:00、13:00–17:00（Asia/Shanghai）",
                    ) === true,
            ),
        ).toBeInTheDocument();
        await user.click(screen.getByRole("button", { name: "提交留言" }));
        expect(await screen.findByRole("alert")).toHaveTextContent("网络连接中断");
        expect(screen.getByRole("button", { name: "提交留言" })).toBeEnabled();
        await user.click(screen.getByRole("button", { name: "提交留言" }));
        await screen.findByText("留言已提交。客服将在工作时间内按你留下的邮箱跟进。");
        expect(formBodies).toHaveLength(2);
        expect(formBodies[1]).toEqual(formBodies[0]);
        expect(vi.mocked(post).mock.calls.find(([path]) => path.endsWith("/handoffs"))?.[1]).toMatchObject({
            requestId: "handoff-offline",
        });
        expect(sessionStorage.getItem(payloadKey)).toBeNull();
    });

    it("restores a pending form after refresh even when its reception was already cancelled", async () => {
        hasEpisode = true;
        sessionStorage.setItem(payloadKey, JSON.stringify(pending));
        renderVisitor();
        expect(await screen.findByLabelText("问题描述")).toHaveValue(pending.content);
        expect(document.querySelector<HTMLInputElement>("#handoff-contact-email")).toHaveValue(pending.email);
        expect(screen.getByRole("button", { name: "提交留言" })).toBeEnabled();
        expect(post).not.toHaveBeenCalled();
    });

    it("recognizes a committed form after refresh without submitting it again", async () => {
        hasEpisode = true;
        submittedRequestId = pending.followupRequestId;
        sessionStorage.setItem(payloadKey, JSON.stringify(pending));
        renderVisitor();
        await screen.findAllByText("邮件跟进已登记");
        expect(sessionStorage.getItem(payloadKey)).toBeNull();
        expect(screen.queryByRole("button", { name: "提交留言" })).not.toBeInTheDocument();
        expect(post).not.toHaveBeenCalled();
    });

    it("接待结束后重新打开页面仍补齐全部人工消息", async () => {
        hasEpisode = true;
        const original = vi.mocked(request).getMockImplementation()!;
        vi.mocked(request).mockImplementation(async (path, init) => {
            if (path.includes("/messages?")) {
                const after = Number(new URL(path, "http://test").searchParams.get("afterSeq"));
                return {
                    messages: Array.from({ length: after === 0 ? 100 : 1 }, (_, index) => ({
                        seq: after + index + 1,
                        messageId: `history-${after + index + 1}`,
                        senderRole: "AGENT",
                        content: `人工记录-${after + index + 1}`,
                    })),
                };
            }
            return original(path, init);
        });
        renderVisitor();
        expect(await screen.findByText("人工记录-101")).toBeInTheDocument();
        expect(screen.getByText("人工记录-1")).toBeInTheDocument();
    });

    it("迟到的旧快照不会把人工服务状态回退到等待接入", async () => {
        let complete!: (value: unknown) => void;
        const delayed = new Promise((resolve) => {
            complete = resolve;
        });
        let latestReads = 0;
        const original = vi.mocked(request).getMockImplementation()!;
        vi.mocked(request).mockImplementation(async (path, init) => {
            if (path.endsWith("/handoffs/latest")) {
                latestReads++;
                if (latestReads === 2) return delayed;
                return { episode: { ...closedEpisode, status: latestReads >= 3 ? "ACTIVE" : "REQUESTED" } };
            }
            return original(path, init);
        });
        renderVisitor();
        await waitFor(() => expect(connectVisitorRealtime).toHaveBeenCalledTimes(1));
        const listener = vi.mocked(connectVisitorRealtime).mock.calls[0][1];
        listener.onConversationChanged("old");
        await waitFor(() => expect(latestReads).toBe(2));
        listener.onConversationChanged("new");
        await screen.findAllByText("人工服务中");
        await act(async () => {
            complete({ episode: { ...closedEpisode, status: "REQUESTED" } });
        });
        expect(screen.getAllByText("人工服务中").length).toBeGreaterThan(0);
        expect(screen.queryAllByText("等待客服接入")).toHaveLength(0);
    });

    it("AI失败前已订阅会话，后台转人工事件能更新页面", async () => {
        const user = userEvent.setup();
        let created = false;
        const original = vi.mocked(request).getMockImplementation()!;
        vi.mocked(request).mockImplementation(async (path, init) => {
            if (path.endsWith("/handoffs/latest") && created)
                return { episode: { ...closedEpisode, status: "REQUESTED" } };
            return original(path, init);
        });
        vi.mocked(streamChat).mockRejectedValue(new Error("AI 暂不可用，人工恢复任务已登记"));
        renderVisitor();
        await waitFor(() => expect(connectVisitorRealtime).toHaveBeenCalledTimes(1));
        await user.type(screen.getByLabelText("输入你的问题"), "请问如何申请展位");
        await user.click(screen.getByRole("button", { name: "发送消息" }));
        await screen.findByText("AI 暂不可用，人工恢复任务已登记");
        created = true;
        vi.mocked(connectVisitorRealtime).mock.calls[0][1].onConversationChanged("system-handoff");
        expect((await screen.findAllByText("等待客服接入")).length).toBeGreaterThan(0);
        expect(connectVisitorRealtime).toHaveBeenCalledTimes(1);
    });
});
