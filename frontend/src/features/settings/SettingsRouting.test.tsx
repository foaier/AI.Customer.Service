import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import SettingsPage from "./SettingsPage";
import { post, put, request } from "@/shared/api/client";
import type { Routing } from "@/shared/types/customer-service";

vi.mock("@/shared/api/client", () => ({ post: vi.fn(), put: vi.fn(), request: vi.fn() }));

let routing: Routing;

beforeEach(() => {
    vi.resetAllMocks();
    routing = {
        version: 1,
        groups: ["support", "backup"].map((id) => ({
            id: `group_${id}`,
            name: id === "support" ? "综合客服组" : "备用客服组",
            description: "",
            enabled: true,
            matchMode: "ANY",
            matchKeywords: [],
            excludedKeywords: [],
            aiInstructions: "",
            members: [{ accountId: "agent-a", displayName: "客服甲" }],
        })),
        routes: ["a", "b"].map((id) => ({
            assistantConfigId: `assistant-${id}`,
            groupIds: ["group_support", "group_backup"],
            defaultGroupId: "group_support",
        })),
    };
    vi.mocked(request).mockImplementation(async (path) => {
        if (path.endsWith("/calendar"))
            return {
                version: 1,
                calendarVersion: "v1",
                zone: "Asia/Shanghai",
                opens: "09:00",
                closes: "18:00",
                workingDays: [1, 2, 3, 4, 5],
                slots: [{ opens: "09:00", closes: "18:00" }],
                overrides: {},
            };
        if (path.endsWith("/chat-notifications"))
            return {
                version: 3,
                enabled: true,
                deploymentEnabled: true,
                publicBaseUrl: "https://support.example.com",
                groups: routing.groups.map((group) => ({
                    id: group.id,
                    name: group.name,
                    enabled: group.enabled,
                    hookConfigured: group.id === "group_support",
                    maskedHook: "••••1234",
                    hookVersion: 1,
                })),
            };
        return routing;
    });
    vi.mocked(put).mockImplementation(async (_path, body) => ({ ...(body as Routing), version: 2 }));
    vi.mocked(post).mockResolvedValue({
        groupName: "综合客服组",
        confidence: 1,
        source: "KEYWORD",
        usedDefaultGroup: false,
    });
});

async function openSettings() {
    const user = userEvent.setup();
    render(<SettingsPage assistant={{ id: "assistant-a", name: "助手 A" }} />);
    await screen.findByPlaceholderText("已配置 ••••1234；输入新值可替换");
    return user;
}

describe("动态分组设置", () => {
    it("已停止人工接待的助手重新打开设置时不会自动选中所有组", async () => {
        routing.routes = routing.routes.filter((route) => route.assistantConfigId !== "assistant-a");
        const user = await openSettings();
        for (const checkbox of screen.getAllByRole("checkbox", { name: "此助手可分配给该组" })) {
            expect(checkbox).not.toBeChecked();
        }
        await user.click(screen.getByRole("button", { name: "保存分组与路由" }));
        await waitFor(() => expect(put).toHaveBeenCalled());
        expect(
            (vi.mocked(put).mock.calls[0][1] as Routing).routes.some(
                (route) => route.assistantConfigId === "assistant-a",
            ),
        ).toBe(false);
    });

    it("保留输入时的换行，并在预览和保存时清理关键词", async () => {
        const user = await openSettings();
        const card = within(screen.getAllByRole("article")[0]);
        const matches = card.getByLabelText("匹配词（每行一个）");
        const exclusions = card.getByLabelText("排除词（每行一个）");
        await user.type(matches, " invoice {Enter}refund{Enter}");
        await user.type(exclusions, " spam {Enter}jobs{Enter}");
        expect(matches).toHaveValue(" invoice \nrefund\n");
        expect(exclusions).toHaveValue(" spam \njobs\n");
        await user.type(screen.getByPlaceholderText("例如：发票抬头填错了，应该如何修改？"), "invoice");
        await user.click(screen.getByRole("button", { name: "测试分组分配" }));
        await waitFor(() => expect(post).toHaveBeenCalled());
        expect(vi.mocked(post).mock.calls[0][1]).toMatchObject({
            groups: [
                expect.objectContaining({ matchKeywords: ["invoice", "refund"], excludedKeywords: ["spam", "jobs"] }),
                expect.anything(),
            ],
        });
        await user.click(screen.getByRole("button", { name: "保存分组与路由" }));
        await waitFor(() => expect(put).toHaveBeenCalled());
        expect((vi.mocked(put).mock.calls[0][1] as Routing).groups[0]).toMatchObject({
            matchKeywords: ["invoice", "refund"],
            excludedKeywords: ["spam", "jobs"],
        });
    });

    it("停用共享默认组时要求选择替代组，并一起保存所有助手的路由", async () => {
        const user = await openSettings();
        await user.click(within(screen.getAllByRole("article")[0]).getByRole("checkbox", { name: "接单中" }));
        await user.click(screen.getByRole("button", { name: "保存分组与路由" }));
        expect(await screen.findByRole("alert")).toHaveTextContent("请为助手 assistant-b 选择替代默认组");
        expect(put).not.toHaveBeenCalled();
        await user.selectOptions(screen.getByLabelText("助手 assistant-b 的替代默认组"), "group_backup");
        await user.click(screen.getByRole("button", { name: "保存分组与路由" }));
        await waitFor(() => expect(put).toHaveBeenCalled());
        const payload = vi.mocked(put).mock.calls[0][1] as Routing;
        expect(payload.groups[0].enabled).toBe(false);
        expect(payload.routes).toHaveLength(2);
        for (const route of payload.routes)
            expect(route).toMatchObject({ groupIds: ["group_backup"], defaultGroupId: "group_backup" });
    });

    it.each(["group_backup", "STOP_HANDOFF"])("共享助手失去最后一个组时可明确选择 %s", async (choice) => {
        routing.routes[1].groupIds = ["group_support"];
        const user = await openSettings();
        await user.click(within(screen.getAllByRole("article")[0]).getByRole("checkbox", { name: "接单中" }));
        await user.selectOptions(screen.getByLabelText("助手 assistant-b 的替代默认组"), choice);
        await user.click(screen.getByRole("button", { name: "保存分组与路由" }));
        await waitFor(() => expect(put).toHaveBeenCalled());
        const savedRoute = (vi.mocked(put).mock.calls[0][1] as Routing).routes.find(
            (route) => route.assistantConfigId === "assistant-b",
        );
        if (choice === "STOP_HANDOFF") expect(savedRoute).toBeUndefined();
        else expect(savedRoute).toMatchObject({ groupIds: ["group_backup"], defaultGroupId: "group_backup" });
    });

    it("停用共享非默认组时保留其他助手的有效默认组", async () => {
        routing.routes[1].defaultGroupId = "group_backup";
        const user = await openSettings();
        await user.click(within(screen.getAllByRole("article")[0]).getByRole("checkbox", { name: "接单中" }));
        expect(screen.queryByLabelText("助手 assistant-b 的替代默认组")).not.toBeInTheDocument();
        await user.click(screen.getByRole("button", { name: "保存分组与路由" }));
        await waitFor(() => expect(put).toHaveBeenCalled());
        expect((vi.mocked(put).mock.calls[0][1] as Routing).routes).toContainEqual({
            assistantConfigId: "assistant-b",
            groupIds: ["group_backup"],
            defaultGroupId: "group_backup",
        });
    });

    it("保存分组后保留通知草稿，同时显示已保存的新组和组名", async () => {
        const user = await openSettings();
        const hook = screen.getByPlaceholderText("已配置 ••••1234；输入新值可替换");
        await user.type(hook, "replacement-hook-123");
        const site = screen.getByLabelText("客服站点地址");
        await user.clear(site);
        await user.type(site, "https://new.example.com");
        await user.click(screen.getByLabelText("启用消息推送"));
        const name = within(screen.getAllByRole("article")[0]).getByLabelText("分组名称");
        await user.clear(name);
        await user.type(name, "更新后的客服组");
        await user.click(screen.getByRole("button", { name: "新增客服组" }));
        expect(screen.getAllByLabelText("群机器人 Hook ID")).toHaveLength(2);
        await user.click(screen.getByRole("button", { name: "保存分组与路由" }));
        await screen.findByText("分组与助手路由已保存。");
        expect(screen.getAllByLabelText("群机器人 Hook ID")).toHaveLength(3);
        expect(screen.getAllByText("更新后的客服组").length).toBeGreaterThan(0);
        expect(hook).toHaveValue("replacement-hook-123");
        expect(site).toHaveValue("https://new.example.com");
        expect(screen.getByLabelText("启用消息推送")).not.toBeChecked();
        expect(screen.getByRole("button", { name: "保存通知配置" })).toBeEnabled();
        expect(request).toHaveBeenCalledTimes(3);
    });
});
