import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, expect, it, vi } from "vitest";
import FollowupsPage from "./FollowupsPage";
import { request } from "@/shared/api/client";

vi.mock("@/shared/api/client", () => ({ request: vi.fn(), post: vi.fn() }));
vi.mock("@/shared/realtime/agentConnection", () => ({ subscribeAgentRealtime: vi.fn(() => () => undefined) }));

beforeEach(() => vi.resetAllMocks());

it("翻页不会废弃仍在加载的工单详情，保留已选择工单", async () => {
    let complete!: (value: unknown) => void;
    const detail = new Promise((resolve) => {
        complete = resolve;
    });
    vi.mocked(request).mockImplementation(async (path) => {
        if (path.includes("/agents/followups?")) {
            const page = new URLSearchParams(path.split("?")[1]).get("page");
            return {
                hasMore: page === "1",
                followups: [
                    {
                        scope: { conversationId: "conversation", assistantConfigId: "assistant-a" },
                        episodeId: `episode-${page}`,
                        ticketId: `ticket-${page}`,
                        state: "CLAIMED",
                        version: 1,
                        assignedTo: "agent-a",
                        submittedAt: "2026-12-09T10:00:00+08:00",
                    },
                ],
            };
        }
        if (path.endsWith("/form")) return detail;
        return { state: "OPEN", version: 1 };
    });
    const user = userEvent.setup();
    render(<FollowupsPage assistant={{ id: "assistant-a", name: "客服助手" }} />);
    await user.click(await screen.findByRole("button", { name: /ticket-1/ }));
    expect(screen.getByText("正在读取工单详情")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "下一页" }));
    await screen.findByRole("button", { name: /ticket-2/ });
    await act(async () => {
        complete({ state: "CLAIMED", version: 1, content: "第一页工单正文" });
    });
    expect(await screen.findByText("第一页工单正文")).toBeInTheDocument();
    expect(screen.queryByText("正在读取工单详情")).not.toBeInTheDocument();
});
