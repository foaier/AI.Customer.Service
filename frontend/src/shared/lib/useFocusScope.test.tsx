import { useRef, useState } from "react";
import { fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { useFocusScope } from "./useFocusScope";

function DialogFixture() {
    const [open, setOpen] = useState(false);
    const dialog = useRef<HTMLDivElement>(null);
    useFocusScope(dialog, open, () => setOpen(false));
    return (
        <>
            <button onClick={() => setOpen(true)}>打开对话框</button>
            {open && (
                <div ref={dialog} role="dialog" aria-modal="true">
                    <button>第一个动作</button>
                    <button>最后一个动作</button>
                </div>
            )}
        </>
    );
}

describe("模态对话框的键盘操作", () => {
    it("打开时限制滚动和键盘焦点，Escape 关闭后恢复触发焦点", async () => {
        const user = userEvent.setup();
        render(<DialogFixture />);
        const trigger = screen.getByRole("button", { name: "打开对话框" });
        await user.click(trigger);
        expect(document.body.style.overflow).toBe("hidden");
        const first = screen.getByRole("button", { name: "第一个动作" });
        const last = screen.getByRole("button", { name: "最后一个动作" });
        expect(first).toHaveFocus();
        await user.tab({ shift: true });
        expect(last).toHaveFocus();
        await user.keyboard("{Escape}");
        expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
        expect(document.body.style.overflow).toBe("");
        expect(trigger).toHaveFocus();
    });

    it("Tab 到对话框末尾后回到首个动作", async () => {
        const user = userEvent.setup();
        render(<DialogFixture />);
        await user.click(screen.getByRole("button", { name: "打开对话框" }));
        const first = screen.getByRole("button", { name: "第一个动作" });
        const last = screen.getByRole("button", { name: "最后一个动作" });
        last.focus();
        fireEvent.keyDown(document, { key: "Tab" });
        expect(first).toHaveFocus();
    });
});
