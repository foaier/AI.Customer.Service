import { useEffect, useRef } from "react";
import type { RefObject } from "react";

/**
 * 弹层打开时锁定页面滚动和键盘焦点，关闭后恢复触发元素的焦点。
 */
export function useFocusScope(root: RefObject<HTMLElement | null>, open: boolean, onClose: () => void) {
    const close = useRef(onClose);
    useEffect(() => {
        close.current = onClose;
    }, [onClose]);
    useEffect(() => {
        if (!open || !root.current) return;
        const previous = document.activeElement as HTMLElement | null;
        const overflow = document.body.style.overflow;
        document.body.style.overflow = "hidden";
        const focusable = () =>
            Array.from(
                root.current?.querySelectorAll<HTMLElement>(
                    "a[href],button:not(:disabled),input:not(:disabled),select:not(:disabled),textarea:not(:disabled),[tabindex='0']",
                ) || [],
            ).filter((element) => !element.closest("[hidden]"));
        focusable()[0]?.focus();
        const keydown = (event: KeyboardEvent) => {
            if (event.key === "Escape") {
                event.preventDefault();
                close.current();
            }
            if (event.key !== "Tab") return;
            const elements = focusable();
            const first = elements[0],
                last = elements.at(-1);
            if (!first) {
                event.preventDefault();
                return;
            }
            if (
                event.shiftKey &&
                (document.activeElement === first || !root.current?.contains(document.activeElement))
            ) {
                event.preventDefault();
                last?.focus();
            } else if (
                !event.shiftKey &&
                (document.activeElement === last || !root.current?.contains(document.activeElement))
            ) {
                event.preventDefault();
                first.focus();
            }
        };
        document.addEventListener("keydown", keydown);
        return () => {
            document.body.style.overflow = overflow;
            document.removeEventListener("keydown", keydown);
            previous?.focus();
        };
    }, [root, open]);
}
