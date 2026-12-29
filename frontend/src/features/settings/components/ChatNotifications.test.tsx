import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import ChatNotifications from "./ChatNotifications";
import { put, request } from "@/shared/api/client";

vi.mock("@/shared/api/client", () => ({ post: vi.fn(), put: vi.fn(), request: vi.fn() }));
const groups = [{ id: "group_support", name: "综合客服组", enabled: true }];
const configuration = {
    version: 3,
    enabled: true,
    deploymentEnabled: true,
    publicBaseUrl: "https://support.example.com",
    groups: [{ ...groups[0], hookConfigured: true, maskedHook: "••••1234", hookVersion: 1 }],
};

beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(request).mockResolvedValue(configuration);
    vi.mocked(put).mockResolvedValue({ ...configuration, version: 4 });
});

async function openNotifications() {
    const user = userEvent.setup();
    render(<ChatNotifications groups={groups} />);
    await screen.findByLabelText("群机器人 Hook ID");
    return user;
}

describe("通知凭据编辑", () => {
    it("输入后删空保留已保存凭据，保存其他字段也不发送删除指令", async () => {
        const user = await openNotifications();
        const hook = screen.getByLabelText("群机器人 Hook ID");
        await user.type(hook, "replacement-hook-123");
        await user.clear(hook);
        expect(screen.getByRole("button", { name: "保存通知配置" })).toBeDisabled();
        await user.click(screen.getByLabelText("启用消息推送"));
        await user.click(screen.getByRole("button", { name: "保存通知配置" }));
        await waitFor(() => expect(put).toHaveBeenCalled());
        expect(vi.mocked(put).mock.calls[0][1]).toMatchObject({ enabled: false, groupHooks: {}, clearGroupIds: [] });
    });

    it("明确移除才发送删除指令，并允许在保存前撤销", async () => {
        const user = await openNotifications();
        await user.click(screen.getByRole("button", { name: "移除此组的通知接收人" }));
        expect(screen.getByText("保存后将移除此组的通知接收人。")).toBeInTheDocument();
        await user.click(screen.getByRole("button", { name: "撤销移除通知接收人" }));
        expect(screen.getByRole("button", { name: "保存通知配置" })).toBeDisabled();
        await user.click(screen.getByRole("button", { name: "移除此组的通知接收人" }));
        await user.click(screen.getByRole("button", { name: "保存通知配置" }));
        await waitFor(() => expect(put).toHaveBeenCalled());
        expect(vi.mocked(put).mock.calls[0][1]).toMatchObject({ groupHooks: {}, clearGroupIds: ["group_support"] });
    });

    it("输入替代凭据会取消待删除状态", async () => {
        const user = await openNotifications();
        await user.click(screen.getByRole("button", { name: "移除此组的通知接收人" }));
        await user.type(screen.getByLabelText("群机器人 Hook ID"), "replacement-hook-123");
        await user.click(screen.getByRole("button", { name: "保存通知配置" }));
        await waitFor(() => expect(put).toHaveBeenCalled());
        expect(vi.mocked(put).mock.calls[0][1]).toMatchObject({
            groupHooks: { group_support: "replacement-hook-123" },
            clearGroupIds: [],
        });
    });
});
