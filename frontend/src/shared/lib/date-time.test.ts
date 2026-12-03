import { afterEach, describe, expect, it, vi } from "vitest";
import { withLocalOffset } from "./date-time";

describe("历史查询本地时间", () => {
    afterEach(() => vi.restoreAllMocks());

    it.each([
        [-480, "+08:00"],
        [210, "-03:30"],
        [-345, "+05:45"],
        [0, "+00:00"],
    ])("保留输入时分并附加当地偏移 %s", (offset, suffix) => {
        vi.spyOn(Date.prototype, "getTimezoneOffset").mockReturnValue(offset);
        expect(withLocalOffset("2026-11-09T11:30")).toBe(`2026-11-09T11:30${suffix}`);
    });
});
